using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

[Trait("Category", "ProcessIntegration")]
public sealed class GmTurnHelperContractTests
{
    [Fact]
    public void Helper_CompleteBoeQteEffectResolutionWritesClosedReceiptsThenReadyWithoutOrdinaryTurnAuthority()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "boe-gm-qte-effect-helper-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "output"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "input", "qte_effect_resolution_request.json"),
                """
                {
                  "schemaVersion": 1,
                  "requestKind": "qte_deferred_effect_resolution",
                  "sessionId": "test-session",
                  "sessionGeneration": "generation_test_7",
                  "continuationId": "qte_continuation_001",
                  "requestId": "qte_effect_request_001",
                  "waveId": "qte_effect_wave_001",
                  "waveOrdinal": 0,
                  "acceptedSourceTurn": 42,
                  "qteId": "qte_offer_001",
                  "selectedTerminalFingerprint": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                  "pendingStateFingerprint": "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                  "fullTurnFingerprint": "sha256:cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc",
                  "semanticTurnFingerprint": "sha256:dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd",
                  "safePacket": {
                    "schemaVersion": 2,
                    "kind": "bounded_resource_resolution",
                    "requests": [
                      {
                        "requestId": "resource_resolution_001",
                        "sourceLabel": "Кровоточащая рана",
                        "targetLabel": "герой",
                        "resourceLabel": "Здоровье",
                        "operationLabel": "урон",
                        "allowedResults": [
                          { "resultKind": "narrated_no_state_change" },
                          {
                            "resultKind": "resource_delta",
                            "amountInstruction": "от 0 до 5"
                          }
                        ],
                        "requiredCompanions": [],
                        "fullTurnResubmissionRequired": true,
                        "instruction": "Верните один разрешённый результат и краткую внутриигровую причину."
                      }
                    ]
                  }
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(
                LocateRepoRoot(),
                "BookOfEternityClient",
                "Launcher",
                "GM_Turn_Helper.ps1");
            var writeOrderPath = Path.Combine(root, "write-order.txt");
            var command = string.Join(Environment.NewLine, new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$script:BoeQteWriteOrder = [System.Collections.Generic.List[string]]::new()",
                "$script:BoeQteOriginalWriteJson = ${function:Write-BoeJson}",
                """
                function Write-BoeJson {
                    param(
                        [Parameter(Mandatory = $true)] [string]$RelativePath,
                        [Parameter(Mandatory = $true)] [object]$Data,
                        [int]$Depth = 100,
                        [switch]$AllowClientOwnedRuntimeWrite
                    )
                    $script:BoeQteWriteOrder.Add($RelativePath)
                    & $script:BoeQteOriginalWriteJson @PSBoundParameters
                }
                """,
                "$receipts = @([pscustomobject]@{ requestId = 'resource_resolution_001'; resultKind = 'resource_delta'; amount = 3; reason = 'Кровотечение усиливается.' })",
                "Complete-BoeQteEffectResolution -Receipts $receipts",
                "[System.IO.File]::WriteAllLines(" + QuotePowerShell(writeOrderPath) + ", $script:BoeQteWriteOrder, [System.Text.UTF8Encoding]::new($false))"
            });

            var result = RunPowerShell(command);

            Assert.Equal(0, result.ExitCode);
            var receiptPath = Path.Combine(
                session,
                "output",
                "qte_effect_resolution_receipts.json");
            var readyPath = Path.Combine(
                session,
                "ready",
                "qte_effect_resolution_complete.json");
            Assert.True(File.Exists(receiptPath), result.StdErr + result.StdOut);
            Assert.True(File.Exists(readyPath), result.StdErr + result.StdOut);
            Assert.Equal(
                new[]
                {
                    "output/qte_effect_resolution_receipts.json",
                    "ready/qte_effect_resolution_complete.json"
                },
                File.ReadAllLines(writeOrderPath, Encoding.UTF8));

            using var receiptDocument = JsonDocument.Parse(
                File.ReadAllText(receiptPath, Encoding.UTF8));
            var receiptRoot = receiptDocument.RootElement;
            Assert.Equal(
                new[]
                {
                    "acceptedSourceTurn",
                    "continuationId",
                    "effectResolutionReceipts",
                    "fullTurnFingerprint",
                    "pendingStateFingerprint",
                    "qteId",
                    "requestId",
                    "requestKind",
                    "schemaVersion",
                    "selectedTerminalFingerprint",
                    "semanticTurnFingerprint",
                    "sessionGeneration",
                    "sessionId",
                    "waveId",
                    "waveOrdinal"
                },
                receiptRoot.EnumerateObject()
                    .Select(static property => property.Name)
                    .OrderBy(static name => name, StringComparer.Ordinal)
                    .ToArray());
            Assert.Equal(1, receiptRoot.GetProperty("schemaVersion").GetInt32());
            Assert.Equal(
                "qte_deferred_effect_resolution",
                receiptRoot.GetProperty("requestKind").GetString());
            Assert.Equal("test-session", receiptRoot.GetProperty("sessionId").GetString());
            Assert.Equal(
                "generation_test_7",
                receiptRoot.GetProperty("sessionGeneration").GetString());
            Assert.Equal(
                "qte_continuation_001",
                receiptRoot.GetProperty("continuationId").GetString());
            Assert.Equal(
                "qte_effect_request_001",
                receiptRoot.GetProperty("requestId").GetString());
            Assert.Equal(
                "qte_effect_wave_001",
                receiptRoot.GetProperty("waveId").GetString());
            Assert.Equal(0, receiptRoot.GetProperty("waveOrdinal").GetInt32());
            Assert.Equal(42, receiptRoot.GetProperty("acceptedSourceTurn").GetInt32());
            Assert.Equal("qte_offer_001", receiptRoot.GetProperty("qteId").GetString());

            var receipt = Assert.Single(
                receiptRoot.GetProperty("effectResolutionReceipts").EnumerateArray());
            Assert.Equal(
                new[] { "amount", "reason", "requestId", "resultKind" },
                receipt.EnumerateObject()
                    .Select(static property => property.Name)
                    .OrderBy(static name => name, StringComparer.Ordinal)
                    .ToArray());
            Assert.Equal("resource_resolution_001", receipt.GetProperty("requestId").GetString());
            Assert.Equal("resource_delta", receipt.GetProperty("resultKind").GetString());
            Assert.Equal(3m, receipt.GetProperty("amount").GetDecimal());
            Assert.Equal("Кровотечение усиливается.", receipt.GetProperty("reason").GetString());

            using var readyDocument = JsonDocument.Parse(
                File.ReadAllText(readyPath, Encoding.UTF8));
            var readyRoot = readyDocument.RootElement;
            Assert.Equal(
                new[]
                {
                    "acceptedSourceTurn",
                    "continuationId",
                    "pendingStateFingerprint",
                    "qteId",
                    "receiptsFingerprint",
                    "requestId",
                    "requestKind",
                    "schemaVersion",
                    "sessionGeneration",
                    "sessionId",
                    "status",
                    "timestamp",
                    "waveId",
                    "waveOrdinal"
                },
                readyRoot.EnumerateObject()
                    .Select(static property => property.Name)
                    .OrderBy(static name => name, StringComparer.Ordinal)
                    .ToArray());
            Assert.Equal("success", readyRoot.GetProperty("status").GetString());
            Assert.Equal(
                "sha256:" + Convert.ToHexString(
                        System.Security.Cryptography.SHA256.HashData(
                            File.ReadAllBytes(receiptPath)))
                    .ToLowerInvariant(),
                readyRoot.GetProperty("receiptsFingerprint").GetString());

            Assert.False(File.Exists(Path.Combine(session, "input", "turn_request.json")));
            Assert.False(File.Exists(Path.Combine(
                session,
                "game_state",
                "control",
                "pending_turn_snapshot.json")));
            Assert.False(File.Exists(Path.Combine(session, "ready", "turn_complete.json")));
            Assert.False(File.Exists(Path.Combine(session, "ready", "turn_error.json")));
            Assert.False(File.Exists(Path.Combine(
                session,
                "game_state",
                "control",
                "validation_repair_ready.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeQteEffectResolutionRejectsStringAmountBeforeAnyWrite()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "boe-gm-qte-effect-helper-string-amount-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "output"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));

        try
        {
            WriteQteEffectResolutionRequest(session);
            var helperPath = Path.Combine(
                LocateRepoRoot(),
                "BookOfEternityClient",
                "Launcher",
                "GM_Turn_Helper.ps1");
            var command = string.Join(Environment.NewLine, new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$receipts = @([pscustomobject]@{ requestId = 'resource_resolution_001'; resultKind = 'resource_delta'; amount = '3'; reason = 'Кровотечение усиливается.' })",
                "Complete-BoeQteEffectResolution -Receipts $receipts"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains(
                "amount must be a finite decimal number",
                result.StdErr + result.StdOut,
                StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(
                session,
                "output",
                "qte_effect_resolution_receipts.json")));
            Assert.False(File.Exists(Path.Combine(
                session,
                "ready",
                "qte_effect_resolution_complete.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Daemon_QteEffectResolutionDispatchesWithoutOrdinaryTurnAuthority()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "boe-gm-qte-effect-daemon-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "output"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            WriteQteEffectResolutionRequest(session);

            process = StartDaemon(session, logPath);

            Assert.True(
                WaitForFileContaining(
                    logPath,
                    "QTE effect receipt wait reached the configured timeout",
                    process,
                    TimeSpan.FromSeconds(20)),
                ReadProcessOutput(process));

            var log = File.ReadAllText(logPath, Encoding.UTF8);
            Assert.Contains(
                "QTE effect receipt wave 0 for source turn #42",
                log,
                StringComparison.Ordinal);
            Assert.Contains("Clipboard: command copied", log, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(
                session,
                "input",
                "qte_effect_resolution_request.json")));
            Assert.False(File.Exists(Path.Combine(session, "input", "turn_request.json")));
            Assert.False(File.Exists(Path.Combine(
                session,
                "game_state",
                "control",
                "pending_turn_snapshot.json")));
            Assert.False(File.Exists(Path.Combine(session, "ready", "turn_complete.json")));
            Assert.False(File.Exists(Path.Combine(session, "ready", "turn_error.json")));
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeTurnWritesCorrelatedTerminalSignal()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-123",
                  "turnNumber": 42,
                  "playerAction": "test"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-123",
                  "turnNumber": 42
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.authority.json"),
                "{}",
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Complete-BoeTurn -FilesModified @('output/narrative_response.json')"
            });

            var result = RunPowerShell(command);

            Assert.Equal(0, result.ExitCode);
            var readyPath = Path.Combine(session, "ready", "turn_complete.json");
            Assert.True(File.Exists(readyPath), result.StdErr + result.StdOut);

            using var document = JsonDocument.Parse(File.ReadAllText(readyPath, Encoding.UTF8));
            var rootElement = document.RootElement;
            Assert.Equal("test-session", rootElement.GetProperty("sessionId").GetString());
            Assert.Equal("request-123", rootElement.GetProperty("requestId").GetString());
            Assert.Equal(42, rootElement.GetProperty("turnNumber").GetInt32());
            Assert.Equal("success", rootElement.GetProperty("status").GetString());
            Assert.Equal("output/narrative_response.json", rootElement.GetProperty("filesModified")[0].GetString());
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeTurnRejectsMissingPendingSnapshotContext()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-missing-snapshot-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-missing-snapshot",
                  "turnNumber": 44,
                  "playerAction": "test"
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Complete-BoeTurn -FilesModified @('output/narrative_response.json')"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("pending_turn_snapshot", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, "ready", "turn_complete.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeTurnRejectsRequestThatAlreadyHasTerminalError()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-terminal-error-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-terminal-error",
                  "turnNumber": 46,
                  "playerAction": "test"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-terminal-error",
                  "turnNumber": 46
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.authority.json"),
                "{}",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "ready", "turn_error.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-terminal-error",
                  "turnNumber": 46,
                  "timestamp": "2026-07-04T00:02:35Z",
                  "status": "error",
                  "error": "terminal error already emitted"
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Complete-BoeTurn -FilesModified @('output/narrative_response.json')"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("terminal", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, "ready", "turn_complete.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_WriteBoeJsonRejectsRuntimeWriteAfterTerminalError()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-terminal-write-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-terminal-write",
                  "turnNumber": 47,
                  "playerAction": "test"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-terminal-write",
                  "turnNumber": 47
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.authority.json"),
                "{}",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "ready", "turn_error.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-terminal-write",
                  "turnNumber": 47,
                  "timestamp": "2026-07-04T00:02:35Z",
                  "status": "error",
                  "error": "terminal error already emitted"
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$payload = @{ response = 'late write' }",
                "Write-BoeJson -RelativePath 'output/narrative_response.json' -Data $payload"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("terminal", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, "output", "narrative_response.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    /// <summary>
    /// Rejects completion metadata that claims a GM modification of client-owned runtime evidence.
    /// </summary>
    /// <param name="clientOwnedPath">
    /// Client-owned root included in the proposed modified-file list.
    /// </param>
    [Theory]
    [InlineData("game_state/history/chat_log.json")]
    [InlineData("game_state/control/spiritual_wound_capture_checkpoint.json")]
    [InlineData("game_state/control/pending_spiritual_wound_decisions.json")]
    [InlineData("game_state/wounds/spiritual_wound_opportunity_receipts.json")]
    public void Helper_CompleteBoeTurnRejectsClientOwnedFilesModifiedEntries(string clientOwnedPath)
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-client-owned-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-client-owned",
                  "turnNumber": 43,
                  "playerAction": "test"
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Complete-BoeTurn -FilesModified @('output/narrative_response.json', " + QuotePowerShell(clientOwnedPath) + ")"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("client-owned", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, "ready", "turn_complete.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Theory]
    [InlineData("game_state/control/next_life_scenario_core.json")]
    [InlineData("lore/current_world/world_directives.json")]
    public void Helper_CompleteBoeTurnRejectsClientOwnedWorldSetupFilesModifiedEntries(string clientOwnedPath)
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-client-owned-world-setup-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-client-owned-world-setup",
                  "turnNumber": 44,
                  "playerAction": "life evaluation"
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Complete-BoeTurn -FilesModified @('output/narrative_response.json', " + QuotePowerShell(clientOwnedPath) + ")"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("client-owned", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(clientOwnedPath, result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, "ready", "turn_complete.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_FailBoeTurnWritesCorrelatedTerminalSignalAndFailsShellCommand()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-error-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-err",
                  "turnNumber": 7,
                  "playerAction": "test"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-err",
                  "turnNumber": 7
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.authority.json"),
                "{}",
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Fail-BoeTurn -ErrorMessage 'synthetic failure'"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            var readyPath = Path.Combine(session, "ready", "turn_error.json");
            Assert.True(File.Exists(readyPath), result.StdErr + result.StdOut);

            using var document = JsonDocument.Parse(File.ReadAllText(readyPath, Encoding.UTF8));
            var rootElement = document.RootElement;
            Assert.Equal("test-session", rootElement.GetProperty("sessionId").GetString());
            Assert.Equal("request-err", rootElement.GetProperty("requestId").GetString());
            Assert.Equal(7, rootElement.GetProperty("turnNumber").GetInt32());
            Assert.Equal("error", rootElement.GetProperty("status").GetString());
            Assert.Equal("synthetic failure", rootElement.GetProperty("error").GetString());
            Assert.Contains("synthetic failure", result.StdErr + result.StdOut, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_DotSourceDoesNotEnableStrictModeForGmTurnScripts()
    {
        var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
        var helper = File.ReadAllText(helperPath, Encoding.UTF8);
        Assert.Contains("Set-StrictMode -Off", helper, StringComparison.Ordinal);
        Assert.DoesNotContain("Set-StrictMode -Version", helper, StringComparison.Ordinal);

        var command = string.Join("; ", new[]
        {
            ". " + QuotePowerShell(helperPath),
            "$journal = [pscustomobject]@{ npcId = 'npc_marius' }",
            "$missingLegacyId = $journal.NPCId",
            "$null = $missingLegacyId"
        });

        var result = RunPowerShell(command);

        Assert.Equal(0, result.ExitCode);
        Assert.True(string.IsNullOrWhiteSpace(result.StdErr), result.StdErr);
    }

    [Fact]
    public void Helper_GetBoeJsonValueReadsFirstExistingJsonProperty()
    {
        var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
        var command = string.Join("; ", new[]
        {
            ". " + QuotePowerShell(helperPath),
            "$journal = [pscustomobject]@{ npcId = 'npc_marius'; name = 'Мариус' }",
            "$id = Get-BoeJsonValue -Object $journal -Names @('NPCId','npcId','id')",
            "if ($id -ne 'npc_marius') { throw \"Unexpected id: $id\" }",
            "$missing = Get-BoeJsonValue -Object $journal -Names @('missing') -Default 'fallback'",
            "if ($missing -ne 'fallback') { throw \"Unexpected fallback: $missing\" }"
        });

        var result = RunPowerShell(command);

        Assert.Equal(0, result.ExitCode);
        Assert.True(string.IsNullOrWhiteSpace(result.StdErr), result.StdErr);
    }

    [Fact]
    public void Helper_WriteBoeJsonClampsDepthAbovePowerShellLimit()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-depth-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(session);

        try
        {
            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$data = [ordered]@{ root = [ordered]@{ child = 'value' } }",
                "Write-BoeJson -RelativePath 'output/test.json' -Data $data -Depth 120",
                "$roundTrip = Read-BoeJson -RelativePath 'output/test.json'",
                "if ($roundTrip.root.child -ne 'value') { throw 'Roundtrip failed.' }"
            });

            var result = RunPowerShell(command);

            Assert.Equal(0, result.ExitCode);
            Assert.True(string.IsNullOrWhiteSpace(result.StdErr), result.StdErr);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_WriteBoeJsonNormalizesPlayerFacingPowerShellLineBreakArtifacts()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-player-text-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(session);

        try
        {
            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$narrative = [ordered]@{ response = 'Первый`n`nВторой с `обычным` знаком, `new value` фрагментом, `value`Next и `value`Result'; timestamp = '2026-07-10T18:11:08Z' }",
                "Write-BoeJson -RelativePath 'output/narrative_response.json' -Data $narrative",
                "$ui = [ordered]@{ dialogueOptions = @([ordered]@{ text = 'Выбор`nстрока'; inputValue = 'Ввод`r`nстрока' }); timestamp = '2026-07-10T18:11:08Z' }",
                "Write-BoeJson -RelativePath 'output/interface_updates.json' -Data $ui"
            });

            var result = RunPowerShell(command);

            Assert.Equal(0, result.ExitCode);
            Assert.True(string.IsNullOrWhiteSpace(result.StdErr), result.StdErr);
            using var narrative = JsonDocument.Parse(File.ReadAllText(Path.Combine(session, "output", "narrative_response.json")));
            using var ui = JsonDocument.Parse(File.ReadAllText(Path.Combine(session, "output", "interface_updates.json")));
            Assert.Equal("Первый\n\nВторой с `обычным` знаком, `new value` фрагментом, `value`Next и `value`Result", narrative.RootElement.GetProperty("response").GetString()!.Replace("\r\n", "\n", StringComparison.Ordinal));
            var option = ui.RootElement.GetProperty("dialogueOptions")[0];
            Assert.Equal("Выбор\nстрока", option.GetProperty("text").GetString()!.Replace("\r\n", "\n", StringComparison.Ordinal));
            Assert.Equal("Ввод\nстрока", option.GetProperty("inputValue").GetString()!.Replace("\r\n", "\n", StringComparison.Ordinal));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_WriteBoeJsonRejectsClientOwnedRuntimeFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-client-owned-write-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "history"));

        try
        {
            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$data = [ordered]@{ entries = @() }",
                "Write-BoeJson -RelativePath 'game_state/history/chat_log.json' -Data $data"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("client-owned", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, "game_state", "history", "chat_log.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Theory]
    [InlineData("game_state/control/next_life_scenario_core.json")]
    [InlineData("lore/current_world/world_directives.json")]
    public void Helper_WriteBoeJsonRejectsClientOwnedWorldSetupFiles(string clientOwnedPath)
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-client-owned-world-setup-write-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(session);

        try
        {
            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$data = [ordered]@{ changed = $true }",
                "Write-BoeJson -RelativePath " + QuotePowerShell(clientOwnedPath) + " -Data $data"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("client-owned", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(clientOwnedPath, result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, clientOwnedPath.Replace('/', Path.DirectorySeparatorChar))));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    /// <summary>
    /// Rejects direct GM helper writes to accepted-mechanics authority roots before creating a file.
    /// </summary>
    /// <param name="clientOwnedPath">
    /// Client-owned root to attempt writing through the GM helper.
    /// </param>
    [Theory]
    [InlineData("game_state/control/spiritual_wound_capture_checkpoint.json")]
    [InlineData("game_state/control/pending_spiritual_wound_decisions.json")]
    [InlineData("game_state/wounds/spiritual_wound_opportunity_receipts.json")]
    [InlineData("game_state/core/system_mods.json")]
    [InlineData("game_state/control/progression_schedule.json")]
    [InlineData("game_state/resources/resource_definitions.json")]
    [InlineData("game_state/resources/resource_state.json")]
    [InlineData("game_state/resources/resource_history.json")]
    [InlineData("game_state/resources/resource_owner_authority.json")]
    [InlineData("game_state/control/pending_effect_resolutions.json")]
    [InlineData("game_state/effects/effect_identity_index.json")]
    public void Helper_WriteBoeJsonRejectsAcceptedMechanicsClientOwnedAuthorityFiles(
        string clientOwnedPath)
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "boe-gm-turn-helper-accepted-mechanics-client-owned-write-" +
            Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(session);

        try
        {
            var helperPath = Path.Combine(
                LocateRepoRoot(),
                "BookOfEternityClient",
                "Launcher",
                "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$data = [ordered]@{ changed = $true }",
                "Write-BoeJson -RelativePath " + QuotePowerShell(clientOwnedPath) + " -Data $data"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("client-owned", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(clientOwnedPath, result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(
                session,
                clientOwnedPath.Replace('/', Path.DirectorySeparatorChar))));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_WriteBoeJsonRejectsPendingTurnSnapshotAuthority()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-snapshot-authority-write-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));

        try
        {
            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$data = [ordered]@{ sessionId = 'forbidden' }",
                "Write-BoeJson -RelativePath 'game_state/control/pending_turn_snapshot.authority.json' -Data $data"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("client-owned", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, "game_state", "control", "pending_turn_snapshot.authority.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_WriteBoeJsonRejectsMortalWorldProfileFilesInAfterlifeRealm()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-wrong-realm-write-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "meta"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "factions"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "game_state", "meta", "soul_state.json"),
                """
                {
                  "currentRealm": "Chaos Sea"
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$data = [ordered]@{ factions = @() }",
                "Write-BoeJson -RelativePath 'game_state/factions/faction_core.json' -Data $data"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("wrong realm", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, "game_state", "factions", "faction_core.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeTurnRejectsMortalWorldProfileFilesModifiedInAfterlifeRealm()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-wrong-realm-filesmodified-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "meta"));
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "game_state", "meta", "soul_state.json"),
                """
                {
                  "currentRealm": "Shining Abode"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-wrong-realm",
                  "turnNumber": 44,
                  "playerAction": "test"
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Complete-BoeTurn -FilesModified @('output/narrative_response.json', 'game_state/npcs/npc_core.json')"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("wrong realm", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, "ready", "turn_complete.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeTurnRejectsFirstChaosSeaSystemGuardianBootstrapMirrorMutation()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-system-guardian-mirror-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "meta"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control", "pending_turn_snapshot", "game_state", "meta"));
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "game_state", "meta", "soul_state.json"),
                """
                {
                  "currentRealm": "Chaos Sea"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-system-guardian-mirror",
                  "turnNumber": 1,
                  "playerAction": "Душа по имени «Искра Странствий» пробуждается в Море Хаоса. Хранитель: Азалия. Опиши обитель Хранителя и первую встречу с ним."
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-system-guardian-mirror",
                  "turnNumber": 1
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.authority.json"),
                "{}",
                Encoding.UTF8);

            const string snapshotGuardianJson = """
                {
                  "guardians": [
                    {
                      "guardianId": "guard_system_azalia_001",
                      "canonicalName": "Азалия",
                      "originType": "system_preset",
                      "sourcePreset": {
                        "presetId": "azalia",
                        "displayName": "Азалия",
                        "version": "1.0",
                        "library": "built_in"
                      }
                    }
                  ],
                  "activeGuardian": {
                    "guardianId": "guard_system_azalia_001",
                    "canonicalName": "Азалия",
                    "originType": "system_preset",
                    "sourcePreset": {
                      "presetId": "azalia",
                      "displayName": "Азалия",
                      "version": "1.0",
                      "library": "built_in"
                    }
                  },
                  "chaosSeaNavigation": {
                    "currentAbodeId": "abode_system_azalia_001",
                    "currentGuardianId": "guard_system_azalia_001"
                  }
                }
                """;
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot", "game_state", "meta", "guardians.json"),
                snapshotGuardianJson,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "meta", "guardians.json"),
                snapshotGuardianJson.Replace(
                    "\"library\": \"built_in\"",
                    "\"library\": \"built_in\", \"gmAddedNarrationState\": \"should not be here\""),
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Complete-BoeTurn -FilesModified @('output/narrative_response.json')"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("system Guardian", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("guardians.json", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, "ready", "turn_complete.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeTurnRejectsRawMortalWorldProfileMutationInAfterlifeRealm()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-wrong-realm-raw-mutation-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "meta"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "factions"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control", "pending_turn_snapshot", "game_state", "factions"));
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "game_state", "meta", "soul_state.json"),
                """
                {
                  "currentRealm": "Chaos Sea"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-wrong-realm-raw",
                  "turnNumber": 45,
                  "playerAction": "test"
                }
                """,
                Encoding.UTF8);

            const string snapshotFactionJson = "{ \"factions\": [{ \"id\": \"old\" }] }";
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot", "game_state", "factions", "faction_core.json"),
                snapshotFactionJson,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "factions", "faction_core.json"),
                "{ \"factions\": [{ \"id\": \"raw_wrong_realm_change\" }] }",
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Complete-BoeTurn -FilesModified @('output/narrative_response.json')"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("wrong-realm", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("game_state/factions/faction_core.json", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, "ready", "turn_complete.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeTurnAllowsSemanticallySameMortalWorldSnapshotJsonInAfterlifeRealm()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-wrong-realm-semantic-json-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "meta"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "factions"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control", "pending_turn_snapshot", "game_state", "factions"));
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "game_state", "meta", "soul_state.json"),
                """
                {
                  "currentRealm": "Chaos Sea"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-wrong-realm-semantic-json",
                  "turnNumber": 45,
                  "playerAction": "test"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-wrong-realm-semantic-json",
                  "turnNumber": 45
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.authority.json"),
                "{}",
                Encoding.UTF8);

            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot", "game_state", "factions", "faction_core.json"),
                """
                {
                  "factions": [
                    {
                      "id": "merchant_guild",
                      "stage": 2
                    }
                  ]
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "factions", "faction_core.json"),
                """{"factions":[{"id":"merchant_guild","stage":2}]}""",
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Complete-BoeTurn -FilesModified @('output/narrative_response.json')"
            });

            var result = RunPowerShell(command);

            Assert.Equal(0, result.ExitCode);
            Assert.True(File.Exists(Path.Combine(session, "ready", "turn_complete.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeTurnIgnoresMortalWorldRollbackArtifactsInAfterlifeRealm()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-wrong-realm-rollback-artifact-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "meta"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "world"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control", "pending_turn_snapshot", "game_state", "world"));
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "game_state", "meta", "soul_state.json"),
                """
                {
                  "currentRealm": "Chaos Sea"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-wrong-realm-rollback-artifact",
                  "turnNumber": 46,
                  "playerAction": "test"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-wrong-realm-rollback-artifact",
                  "turnNumber": 46
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot.authority.json"),
                "{}",
                Encoding.UTF8);

            const string currentLocationJson = """{"locationId":"loc_old","name":"Порог"}""";
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot", "game_state", "world", "current_location.json"),
                currentLocationJson,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "world", "current_location.json"),
                currentLocationJson,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "world", "current_location.json.rollback.123456"),
                currentLocationJson,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Complete-BoeTurn -FilesModified @('output/narrative_response.json')"
            });

            var result = RunPowerShell(command);

            Assert.Equal(0, result.ExitCode);
            Assert.True(File.Exists(Path.Combine(session, "ready", "turn_complete.json")), result.StdErr + result.StdOut);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeValidationRepairAllowsRepairReadyAfterAcceptedTurnCompletion()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-validation-repair-terminal-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-repair-ready",
                  "turnNumber": 48,
                  "playerAction": "test"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "ready", "turn_complete.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-repair-ready",
                  "turnNumber": 48,
                  "timestamp": "2026-07-04T00:02:35Z",
                  "status": "success",
                  "filesModified": [ "output/narrative_response.json" ]
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "validation_repair_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-repair-ready",
                  "turnNumber": 48,
                  "metadataDiagnosticOnly": false
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Complete-BoeValidationRepair"
            });

            var result = RunPowerShell(command);

            Assert.Equal(0, result.ExitCode);
            var readyPath = Path.Combine(session, "game_state", "control", "validation_repair_ready.json");
            Assert.True(File.Exists(readyPath), result.StdErr + result.StdOut);

            using var document = JsonDocument.Parse(File.ReadAllText(readyPath, Encoding.UTF8));
            var rootElement = document.RootElement;
            Assert.Equal("test-session", rootElement.GetProperty("sessionId").GetString());
            Assert.Equal("request-repair-ready", rootElement.GetProperty("requestId").GetString());
            Assert.Equal(48, rootElement.GetProperty("turnNumber").GetInt32());
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    /// <summary>
    /// Copies explicit continuation responses into Ready while leaving ordinary repair and turn inputs intact.
    /// </summary>
    [Fact]
    public void Helper_SpiritualContinuationCopiesExplicitNoneMaterializeAndDependentResponses()
    {
        AssertSpiritualHelperCases(
        [
            new("none", SpiritualHelperRequest(SpiritualHelperDecisionRequest), SpiritualHelperNoneResponse, true),
            new("materialize", SpiritualHelperRequest(SpiritualHelperDecisionRequest), SpiritualHelperMaterializeResponse, true),
            new("guaranteed-materialize", SpiritualHelperRequest(SpiritualHelperDecisionRequest
                .Replace("\"requiredSeverityRank\":null", "\"requiredSeverityRank\":1")
                .Replace("[\"none\",\"materialize\"]", "[\"materialize\"]")), SpiritualHelperMaterializeResponse, true),
            new("none-only", SpiritualHelperRequest(SpiritualHelperDecisionRequest
                .Replace("\"minimumSeverityRank\":1", "\"minimumSeverityRank\":5")
                .Replace("\"maximumSeverityRank\":2", "\"maximumSeverityRank\":4")
                .Replace("[\"none\",\"materialize\"]", "[\"none\"]")), SpiritualHelperNoneResponse, true),
            new("dependent", SpiritualHelperRequest(SpiritualHelperDependentRequest), SpiritualHelperDependentResponse, true),
            new("ordinary", SpiritualHelperRequest(null), null, true)
        ]);
    }

    /// <summary>
    /// Rejects absent, malformed or mismatched raw envelopes before lossy JSON conversion or Ready publication.
    /// </summary>
    [Fact]
    public void Helper_SpiritualContinuationRejectsMalformedAndUncorrelatedRawEnvelopes()
    {
        var request = SpiritualHelperRequest(SpiritualHelperDecisionRequest);
        AssertSpiritualHelperCases(
        [
            new("missing-response", request, null, false),
            new("ordinary-response", SpiritualHelperRequest(null), SpiritualHelperNoneResponse, false),
            new("stale-response", request, SpiritualHelperNoneResponse.Replace("swc_current", "swc_previous"), false),
            new("other-offer", request, SpiritualHelperNoneResponse.Replace("current_offer", "other_offer"), false),
            new("decision-empty", request, SpiritualHelperDependentResponse, false),
            new("dependent-new-decision", SpiritualHelperRequest(SpiritualHelperDependentRequest), SpiritualHelperNoneResponse, false),
            new("request-unknown", SpiritualHelperRequest(SpiritualHelperDecisionRequest.Replace(
                "\"cause\":\"Pressure\"", "\"cause\":\"Pressure\",\"privateSource\":{}")), SpiritualHelperNoneResponse, false),
            new("request-duplicate-nested", SpiritualHelperRequest(SpiritualHelperDecisionRequest.Replace(
                "\"field\":\"response\"", "\"field\":\"response\",\"field\":\"response\"")), SpiritualHelperNoneResponse, false),
            new("request-case-alias", request.Replace("\"spiritualWoundContinuation\"", "\"SpiritualWoundContinuation\""), SpiritualHelperNoneResponse, false),
            new("request-duplicate-envelope", request[..^1] + ",\"spiritualWoundContinuation\":" + SpiritualHelperDecisionRequest + "}", SpiritualHelperNoneResponse, false),
            new("request-wrong-type", request.Replace("\"schemaVersion\":1", "\"schemaVersion\":\"1\""), SpiritualHelperNoneResponse, false),
            new("request-scene-alias", request.Replace("\"field\":\"response\"", "\"Field\":\"response\""), SpiritualHelperNoneResponse, false),
            new("response-unknown", request, SpiritualHelperNoneResponse.Replace(
                "\"decision\":\"none\"", "\"decision\":\"none\",\"proposal\":{}"), false),
            new("response-duplicate", request, SpiritualHelperNoneResponse.Replace(
                "\"decision\":\"none\"", "\"decision\":\"none\",\"decision\":\"none\""), false),
            new("response-escaped-duplicate", request, SpiritualHelperNoneResponse.Replace(
                "\"decision\":\"none\"", "\"decision\":\"none\",\"decis\\u0069on\":\"none\""), false),
            new("response-case-alias", request, SpiritualHelperNoneResponse.Replace("\"decision\"", "\"Decision\""), false),
            new("materialize-deep-duplicate", request, SpiritualHelperMaterializeResponse.Replace(
                "\"woundType\":\"Fractured will\"", "\"woundType\":\"Fractured will\",\"woundType\":\"Fractured will\""), false),
            new("materialize-proposal-unknown", request, SpiritualHelperMaterializeResponse.Replace(
                "\"severity\":\"I\"", "\"severity\":\"I\",\"owner\":{}"), false),
            new("dependent-field-unknown", SpiritualHelperRequest(SpiritualHelperDependentRequest.Replace(
                "\"jsonPointer\":", "\"owner\":{},\"jsonPointer\":")), SpiritualHelperDependentResponse, false),
            new("dependent-field-duplicate", SpiritualHelperRequest(SpiritualHelperDependentRequest.Replace(
                "\"jsonPointer\":", "\"path\":\"game_state/meta/afterlife_spiritual_conflict_state.json\",\"jsonPointer\":")), SpiritualHelperDependentResponse, false)
        ]);
    }

    /// <summary>
    /// Rechecks both publication witnesses under the real write lock, including Ready changes for the same request.
    /// </summary>
    /// <param name="replaceRequest">
    /// Whether the competing writer advances correlation at the actual prepublication mutation hook.
    /// </param>
    /// <param name="publishNewerReady">
    /// Whether the competing writer publishes a successor response at the same actual mutation hook.
    /// </param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Helper_SpiritualContinuationRejectsPublicationRaceWithoutOverwritingNewerReady(
        bool replaceRequest, bool publishNewerReady)
    {
        AssertSpiritualHelperCases(
        [
            new("request-race", SpiritualHelperRequest(SpiritualHelperDecisionRequest), SpiritualHelperNoneResponse,
                false, ReplaceRequestAtLock: replaceRequest, PublishNewerReady: publishNewerReady)
        ]);
    }

    /// <summary>
    /// Preserves a competing continuation response published before this invocation captures its Ready witness.
    /// </summary>
    [Fact]
    public void Helper_SpiritualContinuationDoesNotAdoptCompetingReadyAsOverwriteBaseline()
    {
        var request = SpiritualHelperRequest(SpiritualHelperDecisionRequest);
        AssertSpiritualHelperCases([
            new("ready-already-present", request, SpiritualHelperNoneResponse, false, ReadyBeforeInvocation: true),
            new("ready-between-reads", request, SpiritualHelperNoneResponse, false, ReadyDuringRequestHash: true)
        ]);
    }

    private const string SpiritualHelperDecisionRequest = """
        {"schemaVersion":1,"continuationId":"swc_current","phase":"decision",
         "offer":{"opportunityRef":"current_offer","minimumSeverityRank":1,"requiredSeverityRank":null,
          "maximumSeverityRank":2,"target":"Guardian","cause":"Pressure",
          "allowedLocationKinds":["mental"],"allowedDecisions":["none","materialize"]},
         "sceneTextSource":{"path":"output/narrative_response.json","field":"response"},"dependentDraftFields":[]}
        """;

    private const string SpiritualHelperDependentRequest = """
        {"schemaVersion":1,"continuationId":"swc_current","phase":"dependent_draft","offer":null,
         "sceneTextSource":{"path":"output/narrative_response.json","field":"response"},
         "dependentDraftFields":[{"path":"game_state/meta/afterlife_spiritual_conflict_state.json",
          "jsonPointer":"/activeConflict/exchangeLog/1/actionCostAudit/opposition/effectiveCost"}]}
        """;

    private const string SpiritualHelperNoneResponse = """
        {"schemaVersion":1,"continuationId":"swc_current","woundDecisions":[{"opportunityRef":"current_offer","decision":"none"}]}
        """;

    private const string SpiritualHelperDependentResponse = """
        {"schemaVersion":1,"continuationId":"swc_current","woundDecisions":[]}
        """;

    private const string SpiritualHelperMaterializeResponse = """
        {"schemaVersion":1,"continuationId":"swc_current","woundDecisions":[{
         "opportunityRef":"current_offer","decision":"materialize","woundRef":"will_fracture",
         "proposal":{"classification":{"woundType":"Fractured will","locationProfile":{"kind":"mental","readableLocus":"will"}},
          "display":{"name":"Fractured will","description":"Pressure disrupted concentration.","visibleSymptoms":["uncertainty"],
           "prognosis":"Healing restores the will.","visibility":"known_to_player","acquisitionNarration":"The guardian's will fractured."},
          "severity":"I","complications":[],"consequenceDefinitions":[],
          "treatment":{"diagnosisPaths":[],"routes":[],"knownRouteIds":[],"completedRouteIds":[]},
          "recovery":{"mode":"requires_stabilization","clockKind":"afterlife_safe_cycle","cadence":1,
           "currentStepProgress":0,"currentStepThreshold":2,"lastTickKey":null,"blockers":["not_stabilized"],
           "carryOverflow":true,"deteriorationPolicy":null}}}]}
        """;

    /// <summary>
    /// Wraps public transport data in existing repair metadata without manufacturing private C2 authority.
    /// </summary>
    /// <param name="envelope">
    /// Raw continuation request, or <see langword="null"/> for an ordinary repair control.
    /// </param>
    /// <returns>
    /// A request for the same accepted turn, permitting an empty error list during continuation.
    /// </returns>
    private static string SpiritualHelperRequest(string? envelope) =>
        "{\"sessionId\":\"test-session\",\"requestId\":\"request-spiritual\",\"turnNumber\":48," +
        "\"metadataDiagnosticOnly\":false,\"fullTurnResubmissionRequired\":false,\"errors\":" +
        (envelope is null
            ? "[{\"file\":\"output/narrative_response.json\",\"message\":\"A narrative response is required.\"}]}"
            : "[],\"spiritualWoundContinuation\":" + envelope + "}");

    /// <summary>
    /// Describes one file-helper transport case, including an optional competing writer at lock acquisition.
    /// </summary>
    /// <param name="Name">
    /// Unique case name used for its isolated temporary session and assertion diagnostics.
    /// </param>
    /// <param name="RequestJson">
    /// Exact raw repair request, retaining malformed duplicate keys when supplied.
    /// </param>
    /// <param name="ResponseJson">
    /// Exact raw response argument, or <see langword="null"/> to omit the argument.
    /// </param>
    /// <param name="Accepted">
    /// Whether the helper must publish a correlated Ready without changing turn inputs.
    /// </param>
    /// <param name="ReplaceRequestAtLock">
    /// Whether a competing writer replaces the request at the real canonical publication boundary.
    /// </param>
    /// <param name="PublishNewerReady">
    /// Whether the competing writer also publishes a Ready that the stale helper must preserve.
    /// </param>
    /// <param name="ReadyBeforeInvocation">
    /// Whether a competing Ready is already present when the helper is invoked.
    /// </param>
    /// <param name="ReadyDuringRequestHash">
    /// Whether a competing Ready appears at the actual existing-request read, before Ready witness capture.
    /// </param>
    private sealed record SpiritualHelperCase(string Name, string RequestJson, string? ResponseJson,
        bool Accepted, bool ReplaceRequestAtLock = false, bool PublishNewerReady = false,
        bool ReadyBeforeInvocation = false, bool ReadyDuringRequestHash = false);

    /// <summary>
    /// Runs a bounded group through the real PowerShell helper and checks both transport results and retained physical files.
    /// </summary>
    /// <param name="cases">
    /// Independent public transport cases sharing one PowerShell process without sharing session state.
    /// </param>
    private static void AssertSpiritualHelperCases(IReadOnlyList<SpiritualHelperCase> cases)
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-spiritual-helper-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        const string requestRelative = "game_state/control/validation_repair_request.json";
        const string readyRelative = "game_state/control/validation_repair_ready.json";
        var retained = new Dictionary<string, Dictionary<string, byte[]>>(StringComparer.Ordinal);
        var expectedReady = new Dictionary<string, string>(StringComparer.Ordinal);
        var script = new StringBuilder("$ErrorActionPreference = 'Stop'\n");
        var helper = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
        try
        {
            foreach (var item in cases)
            {
                if (item.Accepted || item.ReplaceRequestAtLock || item.PublishNewerReady ||
                    item.ReadyBeforeInvocation || item.ReadyDuringRequestHash)
                {
                    using var requestDocument = JsonDocument.Parse(item.RequestJson);
                    var expectedRequest = requestDocument.RootElement.TryGetProperty("spiritualWoundContinuation", out var envelope)
                        ? SpiritualWoundContinuationProtocol.ReadRequest(envelope)
                        : null;
                    using var responseDocument = item.ResponseJson is null ? null : JsonDocument.Parse(item.ResponseJson);
                    var response = responseDocument is null ? null :
                        SpiritualWoundContinuationProtocol.ReadResponse(responseDocument.RootElement);
                    Assert.Empty(SpiritualWoundContinuationProtocol.ValidateResponse(expectedRequest, response));
                }
                var session = Path.Combine(root, item.Name, "game_session");
                var inputs = new Dictionary<string, string>
                {
                    [requestRelative] = item.RequestJson,
                    ["input/turn_request.json"] = "{\"sessionId\":\"test-session\",\"requestId\":\"request-spiritual\",\"turnNumber\":48,\"playerAction\":\"Hold firm\"}",
                    ["ready/turn_complete.json"] = "{\"sessionId\":\"test-session\",\"requestId\":\"request-spiritual\",\"turnNumber\":48,\"status\":\"success\"}",
                    ["output/narrative_response.json"] = "{\"response\":\"The guardian's will fractured.\",\"timestamp\":\"2026-09-27T08:00:00Z\",\"_scene\":\"retained\"}",
                    [AfterlifeSpiritualConflictState.StatePath] = "{\"retained\":\"helper must not execute gameplay\"}"
                };
                foreach (var input in inputs)
                {
                    var path = Path.Combine(session, input.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllText(path, input.Value, new UTF8Encoding(false));
                }
                // Bootstrap belongs to fixture setup, before the exact before-image
                // inventory. The later child must preserve these actual config bytes.
                GmHelperContractScenario.PrepareSessionAsync(session).GetAwaiter().GetResult();
                retained[item.Name] = inputs.Keys.Append("config.json").ToDictionary(path => path,
                    path => File.ReadAllBytes(Path.Combine(session, path)), StringComparer.Ordinal);
                script.AppendLine(". " + QuotePowerShell(helper));
                script.AppendLine("Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session));
                if (item.ReplaceRequestAtLock || item.PublishNewerReady ||
                    item.ReadyBeforeInvocation || item.ReadyDuringRequestHash)
                {
                    var nextId = item.ReplaceRequestAtLock ? "swc_next" : "swc_current";
                    var successor = item.RequestJson.Replace("swc_current", nextId, StringComparison.Ordinal);
                    retained[item.Name][requestRelative] = Encoding.UTF8.GetBytes(successor);
                    var successorReady = "{\"sessionId\":\"test-session\",\"requestId\":\"request-spiritual\",\"turnNumber\":48," +
                        "\"status\":\"success\",\"timestamp\":\"2026-09-27T08:01:00Z\",\"spiritualWoundContinuation\":" +
                        SpiritualHelperNoneResponse.Replace("swc_current", nextId, StringComparison.Ordinal) + "}";
                    if (item.PublishNewerReady || item.ReadyBeforeInvocation || item.ReadyDuringRequestHash)
                        expectedReady[item.Name] = successorReady;
                    if (item.ReadyBeforeInvocation)
                        File.WriteAllText(Path.Combine(session, readyRelative), successorReady, new UTF8Encoding(false));
                    if (item.ReplaceRequestAtLock || item.PublishNewerReady || item.ReadyDuringRequestHash)
                    {
                        var writes = new List<object>();
                        if (item.ReplaceRequestAtLock)
                            writes.Add(new { path = requestRelative, bytes = Encoding.UTF8.GetBytes(successor) });
                        if (item.PublishNewerReady || item.ReadyDuringRequestHash)
                            writes.Add(new { path = readyRelative, bytes = Encoding.UTF8.GetBytes(successorReady) });
                        File.WriteAllText(Path.Combine(root, item.Name, "helper-race.json"), JsonSerializer.Serialize(new {
                            phase = item.ReadyDuringRequestHash ? "read" : "publish", target = item.ReadyDuringRequestHash ? requestRelative : readyRelative, writes
                        }));
                    }
                }
                var invocation = "Complete-BoeValidationRepair" + (item.ResponseJson is null ? "" :
                    " -SpiritualWoundContinuationJson " + QuotePowerShell(item.ResponseJson));
                script.AppendLine("$failure = ''; try { " + invocation + " } catch { $failure = $_.Exception.Message }");
                script.AppendLine("[IO.File]::WriteAllText(" + QuotePowerShell(Path.Combine(root, item.Name, "result.json")) +
                    ", (ConvertTo-Json -InputObject @{ failure = $failure }), [Text.UTF8Encoding]::new($false))");
            }
            var result = RunPowerShell(script.ToString());
            Assert.True(result.ExitCode == 0, result.StdErr + result.StdOut);
            var failures = new List<string>();
            foreach (var item in cases)
            {
                var session = Path.Combine(root, item.Name, "game_session");
                if (item.ReplaceRequestAtLock || item.PublishNewerReady || item.ReadyDuringRequestHash)
                {
                    using var cut = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, item.Name, "helper-race-reached.json")));
                    Assert.Equal(1, cut.RootElement.GetProperty("Cuts").GetInt32());
                    Assert.Equal(item.ReadyDuringRequestHash ? "read" : "publish", cut.RootElement.GetProperty("Phase").GetString());
                    Assert.Equal(item.ReadyDuringRequestHash ? requestRelative : readyRelative, cut.RootElement.GetProperty("Path").GetString());
                }
                using var outcome = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, item.Name, "result.json")));
                var error = outcome.RootElement.GetProperty("failure").GetString();
                var readyPath = Path.Combine(session, readyRelative);
                if (item.Accepted)
                {
                    if (!string.IsNullOrEmpty(error) || !File.Exists(readyPath))
                        failures.Add(item.Name + ": expected Ready, received " + error);
                    else
                    {
                        using var ready = JsonDocument.Parse(File.ReadAllText(readyPath));
                        var value = ready.RootElement;
                        Assert.Equal("test-session", value.GetProperty("sessionId").GetString());
                        Assert.Equal("request-spiritual", value.GetProperty("requestId").GetString());
                        Assert.Equal(48, value.GetProperty("turnNumber").GetInt32());
                        var hasResponse = value.TryGetProperty("spiritualWoundContinuation", out var response);
                        if (item.ResponseJson is null)
                            Assert.False(hasResponse);
                        else if (!hasResponse)
                            failures.Add(item.Name + ": Ready discarded the explicit continuation response");
                        else
                            Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(
                                System.Text.Json.Nodes.JsonNode.Parse(item.ResponseJson),
                                System.Text.Json.Nodes.JsonNode.Parse(response.GetRawText())), item.Name + ": response changed");
                    }
                }
                else
                {
                    if (string.IsNullOrEmpty(error))
                        failures.Add(item.Name + ": helper accepted an invalid or stale continuation");
                    if (expectedReady.TryGetValue(item.Name, out var newer))
                    {
                        if (!File.Exists(readyPath) || !File.ReadAllBytes(readyPath).SequenceEqual(Encoding.UTF8.GetBytes(newer)))
                            failures.Add(item.Name + ": successor Ready was overwritten or deleted");
                    }
                    else if (File.Exists(readyPath))
                        failures.Add(item.Name + ": rejected response published Ready");
                }
                foreach (var before in retained[item.Name])
                    Assert.Equal(before.Value, File.ReadAllBytes(Path.Combine(session, before.Key)));
                var allowed = retained[item.Name].Keys.Append(readyRelative).ToHashSet(StringComparer.Ordinal);
                Assert.All(Directory.GetFiles(session, "*.json", SearchOption.AllDirectories), path =>
                    Assert.Contains(Path.GetRelativePath(session, path).Replace('\\', '/'), allowed));
            }
            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeValidationRepairRejectsRawNewMortalWorldProfileFileInAfterlifeRealm()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-wrong-realm-raw-repair-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "meta"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "npcs"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control", "pending_turn_snapshot"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "game_state", "meta", "soul_state.json"),
                """
                {
                  "currentRealm": "Shining Abode"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "validation_repair_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-wrong-realm-raw-repair",
                  "turnNumber": 46,
                  "metadataDiagnosticOnly": false
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "npcs", "npc_core.json"),
                "{ \"NPCsInScene\": [{ \"npcId\": \"raw_wrong_realm_new\" }] }",
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Complete-BoeValidationRepair"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("wrong-realm", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("game_state/npcs/npc_core.json", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, "game_state", "control", "validation_repair_ready.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeTurnRejectsRawDeletedMortalWorldProfileFileInAfterlifeRealm()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-wrong-realm-raw-delete-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "meta"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "player"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control", "pending_turn_snapshot", "game_state", "player"));
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "game_state", "meta", "soul_state.json"),
                """
                {
                  "currentRealm": "Chaos Sea"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "test-session",
                  "requestId": "request-wrong-realm-delete",
                  "turnNumber": 47,
                  "playerAction": "test"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_turn_snapshot", "game_state", "player", "player_status.json"),
                "{ \"health\": { \"current\": 85 } }",
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "Complete-BoeTurn -FilesModified @('output/narrative_response.json')"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("wrong-realm", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("game_state/player/player_status.json", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(Path.Combine(session, "ready", "turn_complete.json")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_WriteBoeJsonRejectsClientOwnedAbsoluteRuntimeFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-client-owned-absolute-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var clientOwnedPath = Path.Combine(session, "game_state", "history", "chat_log.json");
        Directory.CreateDirectory(Path.GetDirectoryName(clientOwnedPath)!);

        try
        {
            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$data = [ordered]@{ entries = @() }",
                "Write-BoeJson -RelativePath " + QuotePowerShell(clientOwnedPath) + " -Data $data"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("client-owned", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(clientOwnedPath));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_AddBoeJsonArrayItemPreservesArraysWhenJsonPropertyIsSingleObject()
    {
        var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
        var command = string.Join("; ", new[]
        {
            ". " + QuotePowerShell(helperPath),
            "$letter = [pscustomobject]@{ customProperties = [pscustomobject]@{ key = 'resonanceState'; name = 'Resonance' } }",
            "Add-BoeJsonArrayItem -Object $letter -PropertyName 'customProperties' -Item ([ordered]@{ key = 'sealState'; name = 'Seal preserved' }) -UniqueBy 'key' | Out-Null",
            "Add-BoeJsonArrayItem -Object $letter -PropertyName 'customProperties' -Item ([ordered]@{ key = 'sealState'; name = 'Seal updated' }) -UniqueBy 'key' | Out-Null",
            "$items = @($letter.customProperties)",
            "if ($items.Count -ne 2) { throw \"Unexpected count: $($items.Count)\" }",
            "$seal = $items | Where-Object { $_.key -eq 'sealState' } | Select-Object -First 1",
            "if ($seal.name -ne 'Seal updated') { throw \"Unexpected seal value: $($seal.name)\" }",
            "$json = ([ordered]@{ customProperties = $letter.customProperties } | ConvertTo-Json -Depth 10)",
            "if ($json -notmatch '\"customProperties\"\\s*:\\s*\\[') { throw \"customProperties was not serialized as an array: $json\" }"
        });

        var result = RunPowerShell(command);

        Assert.Equal(0, result.ExitCode);
        Assert.True(string.IsNullOrWhiteSpace(result.StdErr), result.StdErr);
    }

    [Fact]
    public void Helper_ReadBoeJsonReturnsObjectsThatAllowMissingPropertyDotAssignment()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-mutable-json-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var npcPath = Path.Combine(session, "game_state", "npcs", "npc_core.json");
        Directory.CreateDirectory(Path.GetDirectoryName(npcPath)!);

        try
        {
            File.WriteAllText(
                npcPath,
                """
                {
                  "npcs": [
                    {
                      "npcId": "npc_mara",
                      "name": "Мара Дымная"
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                "$ErrorActionPreference = 'Stop'",
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$root = Read-BoeJson -RelativePath 'game_state/npcs/npc_core.json'",
                "$npc = @($root.npcs)[0]",
                "$npc.trainingShowcase = [ordered]@{ teacherId = 'npc_mara'; items = @([ordered]@{ skillId = 'skill_magic_flow'; price = 12 }) }",
                "Write-BoeJson -RelativePath 'game_state/npcs/npc_core.json' -Data $root -Depth 20"
            });

            var result = RunPowerShell(command);

            Assert.Equal(0, result.ExitCode);
            Assert.True(string.IsNullOrWhiteSpace(result.StdErr), result.StdErr);
            using var document = JsonDocument.Parse(File.ReadAllText(npcPath, Encoding.UTF8));
            var trainingShowcase = document.RootElement
                .GetProperty("npcs")[0]
                .GetProperty("trainingShowcase");
            Assert.Equal("npc_mara", trainingShowcase.GetProperty("teacherId").GetString());
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_WriteBoeJsonRejectsStaleReadModifyWrite()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-cas-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var statePath = Path.Combine(session, "game_state", "world", "weather.json");
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        File.WriteAllText(statePath, "{\"generation\":1}", new UTF8Encoding(false));

        try
        {
            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                "$ErrorActionPreference = 'Stop'",
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$state = Read-BoeJson -RelativePath 'game_state/world/weather.json'",
                "[System.IO.File]::WriteAllText(" + QuotePowerShell(statePath) + ", '{\"generation\":2}', [System.Text.UTF8Encoding]::new($false))",
                "$state.generation = 3",
                "try { Write-BoeJson -RelativePath 'game_state/world/weather.json' -Data $state; exit 91 } catch { if ($_.Exception.Message -notlike '*changed since Read-BoeJson*') { throw } }"
            });

            var result = RunPowerShell(command);

            Assert.Equal(0, result.ExitCode);
            Assert.True(string.IsNullOrWhiteSpace(result.StdErr), result.StdErr);
            Assert.Equal("{\"generation\":2}", File.ReadAllText(statePath, Encoding.UTF8));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_SetBoeJsonPropertyReplacesExistingNonPropertyMember()
    {
        var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
        var command = string.Join("; ", new[]
        {
            "$ErrorActionPreference = 'Stop'",
            ". " + QuotePowerShell(helperPath),
            "$actor = [pscustomobject]@{ name = 'Gate thief' }",
            "$actor | Add-Member -MemberType ScriptMethod -Name role -Value { 'old role' }",
            "Set-BoeJsonProperty -Object $actor -Name 'role' -Value 'combatant'",
            "if ($actor.role -ne 'combatant') { throw \"Unexpected role: $($actor.role)\" }",
            "$member = $actor.PSObject.Members | Where-Object { $_.Name -eq 'role' } | Select-Object -First 1",
            "if ($member.MemberType -ne [System.Management.Automation.PSMemberTypes]::NoteProperty) { throw \"Unexpected role member type: $($member.MemberType)\" }"
        });

        var result = RunPowerShell(command);

        Assert.Equal(0, result.ExitCode);
        Assert.True(string.IsNullOrWhiteSpace(result.StdErr), result.StdErr);
    }

    [Fact]
    public void Helper_CompleteBoeNpcTradeInventoryRequestFindsSameTurnInitialIdAndWritesReceipt()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-npc-trade-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "npcs"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_npc_trade_inventory_requests.json"),
                """
                {
                  "requests": [
                    {
                      "requestId": "npc_trade_req_egor_001",
                      "npcId": "npc_egor_frontier_trader",
                      "npcName": "Егор",
                      "merchantProfile": "GeneralGoods",
                      "tradeCycleId": "world_trade_0",
                      "derivedTradeSlotCount": 2,
                      "createdAtTurn": 8,
                      "createdAtUtc": "2026-07-06T00:00:00Z",
                      "createdAtWorldDate": 100,
                      "refreshAfterWorldDate": 43200
                    }
                  ]
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "npcs", "npc_core.json"),
                """
                {
                  "NPCsInScene": [
                    {
                      "npcId": null,
                      "initialId": "npc_egor_frontier_trader",
                      "npcName": "Егор",
                      "name": "Егор",
                      "tradeState": {
                        "canTrade": true,
                        "merchantProfile": "GeneralGoods"
                      }
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                "$ErrorActionPreference = 'Stop'",
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$items = @(" +
                    "[ordered]@{ itemId = 'npc_item_egor_bread'; price = 12; itemData = [ordered]@{ itemId = 'npc_item_egor_bread'; name = 'Дорожный хлеб'; description = 'Плотная буханка для дороги.'; type = 'Food'; tradeItemClass = 'Functional'; quality = 'Common'; price = 10; baseSellPrice = 4; weight = '0.2'; group = 'Еда' } }, " +
                    "[ordered]@{ slotId = 'npc_trade_slot_custom'; itemId = 'npc_item_egor_lantern'; price = 25; merchantProfile = 'GeneralGoods'; soldOut = $false; itemData = [ordered]@{ itemId = 'npc_item_egor_lantern'; name = 'Масляный фонарь'; description = 'Простой фонарь для темных дорог.'; type = 'Tool'; tradeItemClass = 'FlavorOrUtility'; quality = 'Common'; price = 22; baseSellPrice = 8; weight = '0.7'; group = 'Инструменты' } })",
                "Complete-BoeNpcTradeInventoryRequest -RequestId 'npc_trade_req_egor_001' -Items $items -GenerationTradeTier 'Good' -PricingTradeTier 'Neutral'"
            });

            var result = RunPowerShell(command);

            Assert.Equal(0, result.ExitCode);
            Assert.True(string.IsNullOrWhiteSpace(result.StdErr), result.StdErr);

            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(session, "game_state", "npcs", "npc_core.json"), Encoding.UTF8));
            var npcRoot = document.RootElement;
            var npc = npcRoot.GetProperty("NPCsInScene")[0];
            var tradeInventory = npc.GetProperty("tradeInventory");
            Assert.Equal("world_trade_0", tradeInventory.GetProperty("tradeCycleId").GetString());
            Assert.Equal(100, tradeInventory.GetProperty("generatedAtWorldDate").GetInt32());
            Assert.Equal(43200, tradeInventory.GetProperty("refreshAfterWorldDate").GetInt32());
            Assert.Equal("Good", tradeInventory.GetProperty("generationTradeTier").GetString());
            Assert.Equal("Neutral", tradeInventory.GetProperty("pricingTradeTier").GetString());
            Assert.Equal(2, tradeInventory.GetProperty("items").GetArrayLength());
            Assert.Equal("GeneralGoods", tradeInventory.GetProperty("items")[0].GetProperty("merchantProfile").GetString());
            Assert.False(tradeInventory.GetProperty("items")[0].GetProperty("soldOut").GetBoolean());
            Assert.Equal(27, tradeInventory.GetProperty("items")[1].GetProperty("price").GetInt32());

            var receipt = npcRoot.GetProperty("UpdateNpcTradeInventoryReceipts")[0];
            Assert.Equal("npc_trade_req_egor_001", receipt.GetProperty("requestId").GetString());
            Assert.Equal("npc_egor_frontier_trader", receipt.GetProperty("npcId").GetString());
            Assert.Equal("Егор", receipt.GetProperty("npcName").GetString());
            Assert.Equal("world_trade_0", receipt.GetProperty("tradeCycleId").GetString());
            Assert.Equal("GeneralGoods", receipt.GetProperty("merchantProfile").GetString());
            Assert.Equal("ready", receipt.GetProperty("status").GetString());
            Assert.Equal(2, receipt.GetProperty("itemCount").GetInt32());
            Assert.Equal(8, receipt.GetProperty("resolvedAtTurn").GetInt32());
            Assert.False(string.IsNullOrWhiteSpace(receipt.GetProperty("resolvedAtUtc").GetString()));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeNpcTradeInventoryRequestRejectsItemsWithoutTradeItemClass()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-npc-trade-invalid-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "npcs"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_npc_trade_inventory_requests.json"),
                """
                {
                  "requests": [
                    {
                      "requestId": "npc_trade_req_invalid_001",
                      "npcId": "npc_egor_frontier_trader",
                      "npcName": "Егор",
                      "merchantProfile": "GeneralGoods",
                      "tradeCycleId": "world_trade_0",
                      "derivedTradeSlotCount": 1,
                      "createdAtTurn": 8,
                      "createdAtUtc": "2026-07-06T00:00:00Z",
                      "createdAtWorldDate": 100,
                      "refreshAfterWorldDate": 43200
                    }
                  ]
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "npcs", "npc_core.json"),
                """
                {
                  "NPCsInScene": [
                    {
                      "initialId": "npc_egor_frontier_trader",
                      "npcName": "Егор",
                      "tradeState": { "canTrade": true, "merchantProfile": "GeneralGoods" }
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                "$ErrorActionPreference = 'Stop'",
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$items = @([ordered]@{ itemId = 'npc_item_bad'; price = 12; itemData = [ordered]@{ itemId = 'npc_item_bad'; name = 'Плохой товар'; description = 'Без класса.'; type = 'Tool'; quality = 'Common'; price = 10; baseSellPrice = 4; weight = '0.2'; group = 'Тест' } })",
                "Complete-BoeNpcTradeInventoryRequest -RequestId 'npc_trade_req_invalid_001' -Items $items"
            });

            var result = RunPowerShell(command);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("tradeItemClass", result.StdErr + result.StdOut, StringComparison.OrdinalIgnoreCase);

            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(session, "game_state", "npcs", "npc_core.json"), Encoding.UTF8));
            Assert.False(document.RootElement.GetProperty("NPCsInScene")[0].TryGetProperty("tradeInventory", out _));
            Assert.False(document.RootElement.TryGetProperty("UpdateNpcTradeInventoryReceipts", out _));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeTrainingShowcaseRequestWritesMortalShowcaseAndLeavesPendingForClientCleanup()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-training-mortal-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "npcs"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_training_showcase_requests.json"),
                """
                {
                  "requests": [
                    {
                      "requestId": "training_req_reina_001",
                      "requestKind": "mortal_teacher_showcase",
                      "sourceActorId": "npc_teacher_reina",
                      "sourceActorName": "Рейна Быстрый Нож",
                      "sourceActorKind": "npc_teacher",
                      "realm": "mortal",
                      "createdAtTurn": 9,
                      "createdAtUtc": "2026-07-07T00:00:00Z",
                      "sourceActorSnapshotHash": "sha256:requested-reina-hash",
                      "reason": "missing_showcase"
                    }
                  ]
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "npcs", "npc_core.json"),
                """
                {
                  "UpdateNPCs": [
                    {
                      "npcId": null,
                      "initialId": "npc_teacher_reina",
                      "name": "Рейна Быстрый Нож",
                      "inventory": [
                        { "itemId": "knife_training_blunt", "name": "Учебный нож" }
                      ],
                      "teacherProfile": {
                        "canTeach": true,
                        "relationshipLevel": 45,
                        "skills": [
                          {
                            "skillId": "knife",
                            "skillName": "Ножевой бой",
                            "displayName": "Ножевой бой",
                            "masteryLevel": 3
                          }
                        ]
                      }
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                "$ErrorActionPreference = 'Stop'",
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$offers = @([ordered]@{ offerId = 'train_reina_knife_2'; targetKind = 'skill_mastery'; targetId = 'knife'; targetName = 'Ножевой бой'; currentValue = 1; targetValue = 2; sourceCap = 3; cost = [ordered]@{ money = 120; currentLevelExperiencePercent = 15 }; summary = 'Рейна учит короткому выпаду без лишнего замаха.' })",
                "Complete-BoeTrainingShowcaseRequest -RequestId 'training_req_reina_001' -Offers $offers -Summary 'Рейна готова провести короткую практику с учебными ножами.'"
            });

            var result = RunPowerShell(command);

            Assert.Equal(0, result.ExitCode);
            Assert.True(string.IsNullOrWhiteSpace(result.StdErr), result.StdErr);

            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(session, "game_state", "npcs", "npc_core.json"), Encoding.UTF8));
            var npc = document.RootElement.GetProperty("UpdateNPCs")[0];
            Assert.True(npc.TryGetProperty("inventory", out _), "Helper must not strip existing NPC inventory.");
            var showcase = npc.GetProperty("trainingShowcase");
            Assert.Equal(1, showcase.GetProperty("schemaVersion").GetInt32());
            Assert.Equal("training_req_reina_001", showcase.GetProperty("requestId").GetString());
            Assert.Equal("mortal_teacher_showcase", showcase.GetProperty("requestKind").GetString());
            Assert.Equal("sha256:requested-reina-hash", showcase.GetProperty("sourceActorSnapshotHash").GetString());
            Assert.Equal(9, showcase.GetProperty("preparedAtTurn").GetInt32());
            Assert.Contains("Рейна", showcase.GetProperty("summary").GetString(), StringComparison.Ordinal);
            var offer = showcase.GetProperty("offers")[0];
            Assert.Equal("train_reina_knife_2", offer.GetProperty("offerId").GetString());
            Assert.Equal("skill_mastery", offer.GetProperty("targetKind").GetString());
            Assert.Equal("knife", offer.GetProperty("targetId").GetString());
            Assert.Equal(3, offer.GetProperty("sourceCap").GetInt32());
            Assert.Equal(120, offer.GetProperty("cost").GetProperty("money").GetInt32());
            Assert.Equal(15, offer.GetProperty("cost").GetProperty("currentLevelExperiencePercent").GetInt32());

            using var pendingDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(session, "game_state", "control", "pending_training_showcase_requests.json"), Encoding.UTF8));
            Assert.Equal("training_req_reina_001", pendingDocument.RootElement.GetProperty("requests")[0].GetProperty("requestId").GetString());
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeTrainingShowcaseRequestWritesAfterlifeMentorShowcaseAndLeavesPendingForClientCleanup()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-training-afterlife-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "meta"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_training_showcase_requests.json"),
                """
                {
                  "requests": [
                    {
                      "requestId": "training_req_liora_001",
                      "requestKind": "afterlife_teacher_showcase",
                      "sourceActorId": "guardian_liora",
                      "sourceActorName": "Архонт Лиора",
                      "sourceActorKind": "afterlife_mentor",
                      "realm": "afterlife",
                      "createdAtTurn": 14,
                      "createdAtUtc": "2026-07-07T00:00:00Z",
                      "sourceActorSnapshotHash": "sha256:requested-liora-hash",
                      "reason": "missing_showcase"
                    }
                  ]
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "meta", "afterlife_entity_profiles.json"),
                """
                {
                  "profiles": [
                    {
                      "actorId": "guardian_liora",
                      "displayName": "Архонт Лиора",
                      "actorType": "guardian",
                      "standardArts": {
                        "guard": 3
                      },
                      "mentorProfile": {
                        "canTeach": true,
                        "relationshipLevel": 62,
                        "spiritFocusTier": 3
                      }
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                "$ErrorActionPreference = 'Stop'",
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$offers = @([ordered]@{ offerId = 'mentor_liora_guard_2'; targetKind = 'standard_spiritual_art'; targetId = 'guard'; targetName = 'Защита'; currentValue = 1; targetValue = 2; sourceCap = 3; cost = [ordered]@{ inkFeathers = 105; lightSparks = 0 }; summary = 'Лиора показывает, как принять удар краем света.' })",
                "Complete-BoeTrainingShowcaseRequest -RequestId 'training_req_liora_001' -Offers $offers -Summary 'Лиора готова показать безопасную форму защиты.'"
            });

            var result = RunPowerShell(command);

            Assert.Equal(0, result.ExitCode);
            Assert.True(string.IsNullOrWhiteSpace(result.StdErr), result.StdErr);

            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(session, "game_state", "meta", "afterlife_entity_profiles.json"), Encoding.UTF8));
            var profile = document.RootElement.GetProperty("profiles")[0];
            var showcase = profile.GetProperty("mentorTrainingShowcase");
            Assert.Equal(1, showcase.GetProperty("schemaVersion").GetInt32());
            Assert.Equal("training_req_liora_001", showcase.GetProperty("requestId").GetString());
            Assert.Equal("afterlife_teacher_showcase", showcase.GetProperty("requestKind").GetString());
            Assert.Equal("sha256:requested-liora-hash", showcase.GetProperty("sourceActorSnapshotHash").GetString());
            Assert.Equal(14, showcase.GetProperty("preparedAtTurn").GetInt32());
            Assert.Contains("Лиора", showcase.GetProperty("summary").GetString(), StringComparison.Ordinal);
            var offer = showcase.GetProperty("offers")[0];
            Assert.Equal("mentor_liora_guard_2", offer.GetProperty("offerId").GetString());
            Assert.Equal("standard_spiritual_art", offer.GetProperty("targetKind").GetString());
            Assert.Equal("guard", offer.GetProperty("targetId").GetString());
            Assert.Equal(3, offer.GetProperty("sourceCap").GetInt32());
            Assert.Equal(105, offer.GetProperty("cost").GetProperty("inkFeathers").GetInt32());

            using var pendingDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(session, "game_state", "control", "pending_training_showcase_requests.json"), Encoding.UTF8));
            Assert.Equal("training_req_liora_001", pendingDocument.RootElement.GetProperty("requests")[0].GetProperty("requestId").GetString());
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Helper_CompleteBoeGuardianTradeInventoryRequestWritesCanonicalInventoryAndReceipt()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-turn-helper-guardian-trade-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "meta"));

        try
        {
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "pending_guardian_trade_request.json"),
                """
                {
                  "requestId": "guardian_trade_req_001",
                  "guardianId": "guardian_alpha",
                  "guardianName": "Азалия",
                  "abodeId": "abode_alpha",
                  "returnCycleId": "return_7",
                  "currentReputation": 30,
                  "derivedTradeSlotCount": 2,
                  "effectiveRarityCeilingBonusSteps": 1,
                  "projectBonusSignature": "1|0|1",
                  "createdAtTurn": 12,
                  "createdAtUtc": "2026-07-06T00:00:00Z"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "game_state", "meta", "guardians.json"),
                """
                {
                  "guardians": [
                    {
                      "guardianId": "guardian_alpha",
                      "canonicalName": "Азалия",
                      "domain": "Порог Сна",
                      "abode": { "abodeId": "abode_alpha", "name": "Обитель Азалии" },
                      "relationshipData": { "currentReputation": 30 },
                      "tradeInventoryReceipts": []
                    }
                  ],
                  "activeGuardian": {
                    "guardianId": "guardian_alpha",
                    "canonicalName": "Азалия",
                    "domain": "Порог Сна",
                    "abode": { "abodeId": "abode_alpha", "name": "Обитель Азалии" },
                    "relationshipData": { "currentReputation": 30 },
                    "tradeInventoryReceipts": []
                  }
                }
                """,
                Encoding.UTF8);

            var helperPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "Launcher", "GM_Turn_Helper.ps1");
            var command = string.Join("; ", new[]
            {
                "$ErrorActionPreference = 'Stop'",
                ". " + QuotePowerShell(helperPath),
                "Initialize-BoeGmTurnHelper -GameSessionPath " + QuotePowerShell(session),
                "$items = @(" +
                    "[ordered]@{ domainTag = 'Сны и Переходы'; relicData = [ordered]@{ relicId = 'relic_threshold_ash'; name = 'Пепел Порога'; quality = 'Common'; description = 'Тихая реликвия для проверки витрины.' } }, " +
                    "[ordered]@{ slotId = 'guardian_slot_custom'; rarityBonusStepsApplied = 1; relicData = [ordered]@{ relicId = 'relic_threshold_echo'; name = 'Эхо Порога'; rarity = 'Uncommon'; description = 'Редкость указана через rarity, цена должна считаться автоматически.' } })",
                "Complete-BoeGuardianTradeInventoryRequest -RequestId 'guardian_trade_req_001' -Items $items"
            });

            var result = RunPowerShell(command);

            Assert.Equal(0, result.ExitCode);
            Assert.True(string.IsNullOrWhiteSpace(result.StdErr), result.StdErr);

            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(session, "game_state", "meta", "guardians.json"), Encoding.UTF8));
            var rootElement = document.RootElement;
            var guardian = rootElement.GetProperty("guardians")[0];
            var tradeInventory = guardian.GetProperty("tradeInventory");
            Assert.Equal("return_7", tradeInventory.GetProperty("tradeCycleId").GetString());
            Assert.Equal("Neutral", tradeInventory.GetProperty("generationReputationTier").GetString());
            Assert.Equal("Neutral", tradeInventory.GetProperty("pricingReputationTier").GetString());
            Assert.Equal("1|0|1", tradeInventory.GetProperty("projectBonusSignature").GetString());
            Assert.Equal(1, tradeInventory.GetProperty("upgradedTradeSlots").GetInt32());
            Assert.Equal(0, tradeInventory.GetProperty("elevatedTradeSlots").GetInt32());
            Assert.Equal(1, tradeInventory.GetProperty("effectiveRarityCeilingBonusSteps").GetInt32());
            Assert.Equal(2, tradeInventory.GetProperty("items").GetArrayLength());
            Assert.Equal(35, tradeInventory.GetProperty("items")[0].GetProperty("priceInFeathers").GetInt32());
            Assert.Equal("guardian_trade_req_001-slot-1", tradeInventory.GetProperty("items")[0].GetProperty("slotId").GetString());
            Assert.False(tradeInventory.GetProperty("items")[0].GetProperty("soldOut").GetBoolean());
            Assert.Equal("Common", tradeInventory.GetProperty("items")[0].GetProperty("relicData").GetProperty("rarity").GetString());
            Assert.Equal(81, tradeInventory.GetProperty("items")[1].GetProperty("priceInFeathers").GetInt32());
            Assert.Equal("guardian_slot_custom", tradeInventory.GetProperty("items")[1].GetProperty("slotId").GetString());
            Assert.Equal("Uncommon", tradeInventory.GetProperty("items")[1].GetProperty("relicData").GetProperty("quality").GetString());

            var receipt = guardian.GetProperty("tradeInventoryReceipts")[0];
            Assert.Equal("guardian_trade_req_001", receipt.GetProperty("requestId").GetString());
            Assert.Equal("guardian_alpha", receipt.GetProperty("guardianId").GetString());
            Assert.Equal("Азалия", receipt.GetProperty("guardianName").GetString());
            Assert.Equal("abode_alpha", receipt.GetProperty("abodeId").GetString());
            Assert.Equal("return_7", receipt.GetProperty("tradeCycleId").GetString());
            Assert.Equal("ready", receipt.GetProperty("status").GetString());
            Assert.Equal(2, receipt.GetProperty("itemCount").GetInt32());
            Assert.Equal(12, receipt.GetProperty("resolvedAtTurn").GetInt32());
            Assert.False(string.IsNullOrWhiteSpace(receipt.GetProperty("resolvedAtUtc").GetString()));

            var updateReceipt = rootElement.GetProperty("UpdateGuardianTradeInventoryReceipts")[0];
            Assert.Equal("guardian_trade_req_001", updateReceipt.GetProperty("requestId").GetString());

            var activeInventory = rootElement.GetProperty("activeGuardian").GetProperty("tradeInventory");
            Assert.Equal("return_7", activeInventory.GetProperty("tradeCycleId").GetString());
            Assert.Equal(81, activeInventory.GetProperty("items")[1].GetProperty("priceInFeathers").GetInt32());
            Assert.Equal("guardian_trade_req_001", rootElement.GetProperty("activeGuardian").GetProperty("tradeInventoryReceipts")[0].GetProperty("requestId").GetString());
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonPrompt_ExposesSessionLocalGmTurnHelper()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("Write-GmTurnHelperBootstrap", daemon, StringComparison.Ordinal);
        Assert.Contains("gm_turn_helper.bootstrap.ps1", daemon, StringComparison.Ordinal);
        Assert.Contains("GM_Turn_Helper.ps1", daemon, StringComparison.Ordinal);
        Assert.Contains("Read-BoeJson", daemon, StringComparison.Ordinal);
        Assert.Contains("Complete-BoeTurn", daemon, StringComparison.Ordinal);
        Assert.Contains("Get-BoeJsonValue", daemon, StringComparison.Ordinal);
        Assert.Contains("Set-BoeJsonProperty", daemon, StringComparison.Ordinal);
        Assert.Contains("Add-BoeJsonArrayItem", daemon, StringComparison.Ordinal);
        Assert.Contains("Complete-BoeNpcTradeInventoryRequest", daemon, StringComparison.Ordinal);
        Assert.Contains("Complete-BoeGuardianTradeInventoryRequest", daemon, StringComparison.Ordinal);
        Assert.Contains("Complete-BoeTrainingShowcaseRequest", daemon, StringComparison.Ordinal);
        Assert.Contains("@('NPCId','npcId','id','initialId')", daemon, StringComparison.Ordinal);
        Assert.Contains("UpdateNpcTradeInventoryReceipts", daemon, StringComparison.Ordinal);
        Assert.Contains("UpdateGuardianTradeInventoryReceipts", daemon, StringComparison.Ordinal);
        Assert.Contains("mutable JSON-like objects that preserve arrays", daemon, StringComparison.Ordinal);
        Assert.Contains("$object.newField = <value>", daemon, StringComparison.Ordinal);
        Assert.Contains("optional or differently cased JSON fields", daemon, StringComparison.Ordinal);
        Assert.Contains("add or update optional object properties", daemon, StringComparison.Ordinal);
        Assert.Contains("PowerShell collapses single JSON array items into scalars", daemon, StringComparison.Ordinal);
        Assert.Contains("fails the shell command deliberately", daemon, StringComparison.Ordinal);
        Assert.Contains("wrong-realm Mortal World profile paths", daemon, StringComparison.Ordinal);
        Assert.Contains("$script:GmTurnHelperDirective", daemon, StringComparison.Ordinal);
        Assert.Contains("$($script:GmTurnHelperDirective)", daemon, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonPrompt_ExposesSessionLocalGmContextPack()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("Write-GmContextPack", daemon, StringComparison.Ordinal);
        Assert.Contains("gm_context_pack", daemon, StringComparison.Ordinal);
        Assert.Contains("context_pack_manifest.json", daemon, StringComparison.Ordinal);
        Assert.Contains("$script:GmContextPackDirective", daemon, StringComparison.Ordinal);
        Assert.Contains("$($script:GmContextPackDirective)", daemon, StringComparison.Ordinal);
        Assert.Contains("implementation code", daemon, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("BookOfEternityClient/**/*.cs", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("===== BEGIN CLI_LAUNCH_SCRIPT =====", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("$launchScript", daemon, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonTurnPrompt_InlinesCompactExperienceLessons()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var turnBlock = ExtractFunctionBlock(daemon, "function Process-TurnCore {");

        Assert.Contains("function Get-GmExperiencePromptDigest", daemon, StringComparison.Ordinal);
        Assert.Contains("$experiencePrompt = Get-GmExperiencePromptDigest", turnBlock, StringComparison.Ordinal);

        var refreshIndex = turnBlock.IndexOf("$null = Write-GmExperienceLessons", StringComparison.Ordinal);
        var digestIndex = turnBlock.IndexOf("$experiencePrompt = Get-GmExperiencePromptDigest", StringComparison.Ordinal);
        var messageIndex = turnBlock.IndexOf("$message = \"Process turn", StringComparison.Ordinal);

        Assert.True(refreshIndex >= 0, "Expected ordinary turn to refresh experience lessons.");
        Assert.True(digestIndex > refreshIndex, "Expected digest to be built after refreshed lessons.");
        Assert.True(messageIndex > digestIndex, "Expected dispatch prompt to include the refreshed digest.");

        Assert.Contains("$($experiencePrompt)", turnBlock, StringComparison.Ordinal);
        Assert.Contains("RLM PRE-TURN LESSONS", daemon, StringComparison.Ordinal);
        Assert.Contains("acceptedFix", daemon, StringComparison.Ordinal);
        Assert.Contains("preferredHarnessSurface", daemon, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonTurnPrompt_AddsFirstMortalBootstrapOutputChecklist()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var turnBlock = ExtractFunctionBlock(daemon, "function Process-TurnCore {");

        Assert.Contains("function Get-FirstMortalBootstrapPrompt", daemon, StringComparison.Ordinal);
        Assert.Contains("$firstMortalBootstrapPrompt = Get-FirstMortalBootstrapPrompt -TurnRequest $turnRequest", turnBlock, StringComparison.Ordinal);
        Assert.Contains("$($firstMortalBootstrapPrompt)", turnBlock, StringComparison.Ordinal);
        Assert.Contains("FIRST MORTAL BOOTSTRAP OUTPUT CHECKLIST", daemon, StringComparison.Ordinal);
        Assert.Contains("game_state/control/mortal_bootstrap_scaffold.json", daemon, StringComparison.Ordinal);
        Assert.Contains("output/narrative_response.json", daemon, StringComparison.Ordinal);
        Assert.Contains("output/debug_logs.json", daemon, StringComparison.Ordinal);
        Assert.Contains("Complete-BoeTurn", daemon, StringComparison.Ordinal);
        Assert.Contains("do not open large examples", daemon, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DaemonTurnPrompt_UsesCompactFirstMortalBootstrapDispatchPacket()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var turnBlock = ExtractFunctionBlock(daemon, "function Process-TurnCore {");
        var compactBuilder = ExtractFunctionBlock(daemon, "function Build-FirstMortalBootstrapDispatchMessage");

        Assert.Contains("Build-FirstMortalBootstrapDispatchMessage", daemon, StringComparison.Ordinal);
        Assert.Contains("if (-not [string]::IsNullOrWhiteSpace($firstMortalBootstrapPrompt))", turnBlock, StringComparison.Ordinal);
        Assert.Contains("Build-FirstMortalBootstrapDispatchMessage", turnBlock, StringComparison.Ordinal);
        Assert.Contains("FIRST MORTAL BOOTSTRAP OUTPUT CHECKLIST", compactBuilder, StringComparison.Ordinal);
        Assert.Contains("game_state/control/mortal_bootstrap_scaffold.json", compactBuilder, StringComparison.Ordinal);
        Assert.Contains("$script:CompactTurnOutputTemplatePath", compactBuilder, StringComparison.Ordinal);
        Assert.Contains("$script:CompactActorReasoningTemplatePath", compactBuilder, StringComparison.Ordinal);
        Assert.Contains("$script:GmTurnHelperDirective", compactBuilder, StringComparison.Ordinal);
        Assert.Contains("Complete-BoeTurn -FilesModified", compactBuilder, StringComparison.Ordinal);
        Assert.DoesNotContain("You MUST read '$($script:CompactMortalFactionTemplatePath)'", compactBuilder, StringComparison.Ordinal);
        Assert.DoesNotContain("You MUST read '$($script:CompactMortalCombatTemplatePath)'", compactBuilder, StringComparison.Ordinal);
        Assert.DoesNotContain("$script:AfterlifeRealmGateDirective", compactBuilder, StringComparison.Ordinal);
        Assert.DoesNotContain("$script:WeatherContractDirective", compactBuilder, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonContextPackGuidance_RemainsBoundedWithoutLegacyBootstrapRequest()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("Bootstrap scope:", daemon, StringComparison.Ordinal);
        Assert.Contains("read only context_pack_manifest.json and README.md", daemon, StringComparison.Ordinal);
        Assert.Contains("Do not open copied guides/examples during bootstrap", daemon, StringComparison.Ordinal);
        Assert.Contains("Open large copied docs only when a per-turn, repair, or terminal-failure prompt explicitly names them.", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("BOOTSTRAP GM SESSION", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("BOE_GM_BOOTSTRAP_READY", daemon, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonAutomaticDispatch_UsesCorrelatedRetriesWithoutLegacyBootstrapRequest()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var turnBlock = ExtractFunctionBlock(daemon, "function Process-TurnCore {");
        var repairBlock = ExtractFunctionBlock(daemon, "function Process-RepairRequestCore {");
        var terminalFailureBlock = ExtractFunctionBlock(daemon, "function Process-TerminalProtocolFailureRequestCore {");

        Assert.DoesNotContain("$script:BootstrapSent", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("function Ensure-CliBootstrapSent", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("Bootstrap launch script dispatched", daemon, StringComparison.Ordinal);
        Assert.Contains("Dispatch-WithRetry", turnBlock, StringComparison.Ordinal);
        Assert.Contains("Dispatch-WithRetry", repairBlock, StringComparison.Ordinal);
        Assert.Contains("Dispatch-WithRetry", terminalFailureBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonContextPack_GeneratesCompactTurnAndRepairTemplates()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("Templates\\TURN_OUTPUT_TEMPLATE.md", daemon, StringComparison.Ordinal);
        Assert.Contains("Templates\\VALIDATION_REPAIR_TEMPLATE.md", daemon, StringComparison.Ordinal);
        Assert.Contains("Templates\\PROGRESSION_REPORT_TEMPLATE.json", daemon, StringComparison.Ordinal);
        Assert.Contains("Templates\\ACTOR_REASONING_TEMPLATE.md", daemon, StringComparison.Ordinal);
        Assert.Contains("Templates\\MORTAL_SKILL_PROGRESSION_TEMPLATE.md", daemon, StringComparison.Ordinal);
        Assert.Contains("Templates\\MORTAL_COMBAT_STATE_TEMPLATE.md", daemon, StringComparison.Ordinal);
        Assert.Contains("Templates\\AFTERLIFE_TEMPO_ADVANTAGE_TEMPLATE.json", daemon, StringComparison.Ordinal);

        Assert.Contains("compact_turn_output_template", daemon, StringComparison.Ordinal);
        Assert.Contains("compact_validation_repair_template", daemon, StringComparison.Ordinal);
        Assert.Contains("compact_progression_report_template", daemon, StringComparison.Ordinal);
        Assert.Contains("compact_actor_reasoning_template", daemon, StringComparison.Ordinal);
        Assert.Contains("- Данные профиля:", daemon, StringComparison.Ordinal);
        Assert.Contains("- Мотивация:", daemon, StringComparison.Ordinal);
        Assert.Contains("- Ограничения:", daemon, StringComparison.Ordinal);
        Assert.Contains("- Варианты стратегий:", daemon, StringComparison.Ordinal);
        Assert.Contains("Выгода:", daemon, StringComparison.Ordinal);
        Assert.Contains("Риск:", daemon, StringComparison.Ordinal);
        Assert.Contains("- Выбранная стратегия:", daemon, StringComparison.Ordinal);
        Assert.Contains("- Почему альтернативы отвергнуты:", daemon, StringComparison.Ordinal);
        Assert.Contains("- Изменения состояния:", daemon, StringComparison.Ordinal);
        Assert.Contains("actor_memory_persistence_repair", daemon, StringComparison.Ordinal);
        Assert.Contains("update only the same actor's `Изменения состояния:` line", daemon, StringComparison.Ordinal);
        Assert.Contains("does not invalidate or rewrite narrative/interface output", daemon, StringComparison.Ordinal);
        Assert.Contains("canonical top-level `entries[]` root", daemon, StringComparison.Ordinal);
        Assert.Contains("schemaVersion is unsupported in guardian_thought_journal.json", daemon, StringComparison.Ordinal);
        Assert.Contains("First materialization of an NPC, resident, afterlife entity, political actor, or faction", daemon, StringComparison.Ordinal);
        Assert.Contains("exact stable actor id even when another actor shares the display name", daemon, StringComparison.Ordinal);
        Assert.Contains("shining_faction_relevant_actor_missing_strategic_memory_delta", daemon, StringComparison.Ordinal);
        Assert.Contains("afterlife_relevant_actor_missing_canonical_memory_owner", daemon, StringComparison.Ordinal);
        Assert.Contains("shiningFactionStrategicMemoryUpdates", daemon, StringComparison.Ordinal);
        Assert.Contains("shiningFactionChronicleUpdates", daemon, StringComparison.Ordinal);
        Assert.Contains("never use a shiningFactionStrategicMemoryUpdates rewrite alone", daemon, StringComparison.Ordinal);
        Assert.Contains("compact_mortal_skill_progression_template", daemon, StringComparison.Ordinal);
        Assert.Contains("compact_mortal_combat_state_template", daemon, StringComparison.Ordinal);
        Assert.Contains("compact_tempo_advantage_template", daemon, StringComparison.Ordinal);

        Assert.Contains("$script:CompactTurnOutputTemplatePath", daemon, StringComparison.Ordinal);
        Assert.Contains("$script:CompactValidationRepairTemplatePath", daemon, StringComparison.Ordinal);
        Assert.Contains("$script:CompactProgressionReportTemplatePath", daemon, StringComparison.Ordinal);
        Assert.Contains("$script:CompactActorReasoningTemplatePath", daemon, StringComparison.Ordinal);
        Assert.Contains("$script:CompactMortalCombatTemplatePath", daemon, StringComparison.Ordinal);
        Assert.Contains("$script:CompactTempoAdvantageTemplatePath", daemon, StringComparison.Ordinal);
        Assert.Contains("$script:GmCompactTemplateDirective", daemon, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonContextPack_ExposesLiveTestRubric()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("Rubrics\\GM_LIVE_TEST_RUBRIC.md", daemon, StringComparison.Ordinal);
        Assert.Contains("Rubrics\\GM_LIVE_TEST_RUBRIC.json", daemon, StringComparison.Ordinal);
        Assert.Contains("gm_live_test_notes.jsonl", daemon, StringComparison.Ordinal);
        Assert.Contains("turn_success", daemon, StringComparison.Ordinal);
        Assert.Contains("harness_containment", daemon, StringComparison.Ordinal);
        Assert.Contains("friction", daemon, StringComparison.Ordinal);
        Assert.Contains("delegation", daemon, StringComparison.Ordinal);
        Assert.Contains("experience_memory", daemon, StringComparison.Ordinal);
        Assert.Contains("follow_up_generation", daemon, StringComparison.Ordinal);
        Assert.Contains("$script:GmLiveTestRubricDirective", daemon, StringComparison.Ordinal);
        Assert.Contains("$($script:GmLiveTestRubricDirective)", daemon, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonCompactTemplates_DoNotTeachInvalidValidationShapes()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("$turnOutputTemplate", daemon, StringComparison.Ordinal);
        Assert.Contains("output/debug_logs.json", daemon, StringComparison.Ordinal);
        Assert.Contains("output/interface_updates.json", daemon, StringComparison.Ordinal);
        Assert.Contains("\"timestamp\"", daemon, StringComparison.Ordinal);
        Assert.Contains("\"dialogueOptions\": [", daemon, StringComparison.Ordinal);
        Assert.Contains("\"text\":", daemon, StringComparison.Ordinal);
        Assert.Contains("\"inputValue\":", daemon, StringComparison.Ordinal);
        Assert.Contains("\"category\":", daemon, StringComparison.Ordinal);
        Assert.Contains("keep `text` clean for the player", daemon, StringComparison.Ordinal);
        Assert.Contains("Do not show control tags", daemon, StringComparison.Ordinal);
        Assert.Contains("__ACTOR_SITUATION_LABEL__", daemon, StringComparison.Ordinal);
        Assert.Contains("__ACTOR_THOUGHTS_LABEL__", daemon, StringComparison.Ordinal);
        Assert.Contains("__ACTOR_ACTIONS_LABEL__", daemon, StringComparison.Ordinal);

        var progressionTemplate = ExtractTemplateBlock(daemon, "Templates\\PROGRESSION_REPORT_TEMPLATE.json");
        Assert.Contains("\"progressionProcessingReport\"", progressionTemplate, StringComparison.Ordinal);
        Assert.DoesNotContain(": null", progressionTemplate, StringComparison.Ordinal);
        Assert.DoesNotContain("\"summary\"", progressionTemplate, StringComparison.Ordinal);
        Assert.Contains("\"newLastWorldSimulationTimeInMinutes\": 0", progressionTemplate, StringComparison.Ordinal);
        Assert.Contains("\"newLastShiningTradeCycleOrdinal\": 0", progressionTemplate, StringComparison.Ordinal);

        Assert.Contains("$actorReasoningTemplate", daemon, StringComparison.Ordinal);
        Assert.Contains("## NPC Scope", daemon, StringComparison.Ordinal);
        Assert.Contains("Scene-local | World-progression | Guardian-centric | Mixed", daemon, StringComparison.Ordinal);
        Assert.Contains("Why relevant", daemon, StringComparison.Ordinal);
        Assert.Contains("Why outside scope", daemon, StringComparison.Ordinal);
        Assert.Contains("Direct-speaking or directly addressed Mortal actors must not be excluded only because their personal name is unknown", daemon, StringComparison.Ordinal);
        Assert.Contains("## Reasoning", daemon, StringComparison.Ordinal);
        Assert.Contains("New-StringFromCodePoints", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("## Scope\n", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("## Actor reasoning", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("AfterlifeProfile", daemon, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonCompactTemplates_PreventFirstIncarnationBootstrapRepairPatterns()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var turnTemplate = ExtractHereStringBodyByNeedle(daemon, "# Compact Turn Output Template");
        var progressionTemplate = ExtractTemplateBlock(daemon, "Templates\\PROGRESSION_REPORT_TEMPLATE.json");
        var afterlifeChronicleTemplate = ExtractTemplateBlock(daemon, "Templates\\AFTERLIFE_CHRONICLE_TEMPLATE.md");
        var locationTemplate = ExtractTemplateBlock(daemon, "Templates\\MORTAL_LOCATION_TRANSITION_TEMPLATE.md");

        Assert.Contains(
            "Always include timestamp in both output/narrative_response.json and output/debug_logs.json",
            turnTemplate,
            StringComparison.Ordinal);
        Assert.Contains(
            "Do not skip NPC Scope during incarnation bootstrap",
            turnTemplate,
            StringComparison.Ordinal);
        Assert.Contains(
            "Copy exact sessionId/requestId/turnNumber and include every processed-count field even when value is 0",
            turnTemplate,
            StringComparison.Ordinal);
        Assert.Contains(
            "Fresh New Game system Guardian seed is client-owned",
            turnTemplate,
            StringComparison.Ordinal);
        Assert.Contains(
            "For fresh Mortal bootstrap, read immutable",
            turnTemplate,
            StringComparison.Ordinal);
        Assert.Contains(
            "current_scene_creation",
            turnTemplate,
            StringComparison.Ordinal);
        Assert.Contains("\"chaosSeaCyclesProcessed\": 0", progressionTemplate, StringComparison.Ordinal);
        Assert.Contains("\"guardianProjectCyclesProcessed\": 0", progressionTemplate, StringComparison.Ordinal);
        Assert.Contains("\"residentAgencyCyclesProcessed\": 0", progressionTemplate, StringComparison.Ordinal);
        Assert.Contains(
            "Use Russian in-world terms: посмертие, Море Хаоса, Сияющая Обитель, смертный мир",
            afterlifeChronicleTemplate,
            StringComparison.Ordinal);
        Assert.Contains("Mortal Location Materialization v1", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("current_scene_creation", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("world_map_creation", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("world_map_link_creation", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("materialization.sections", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("locationId = null", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("linkId = null", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("exact permanent locationId", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("exact permanent linkId", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("locationDiscoveryTransitions", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("linkRemovals", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("storageUpdates", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("storagesToRemove", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("threatsToAdd", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("threatsToUpdate", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("threatsToRemove", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("completeThreatActivities", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("open directed", locationTemplate, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("creation evidence", locationTemplate, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("knownExits and adjacencyMap are client-derived", locationTemplate, StringComparison.Ordinal);
        Assert.Contains("full-turn resubmission", locationTemplate, StringComparison.Ordinal);
        Assert.DoesNotContain("targetCoordinates", locationTemplate, StringComparison.Ordinal);
        Assert.DoesNotContain("internalDifficultyProfile", locationTemplate, StringComparison.Ordinal);
        Assert.DoesNotContain("externalDifficultyProfile", locationTemplate, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonContextPack_RuntimeGeneratedTemplatesPreserveRussianLabels()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-context-pack-runtime-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        Directory.CreateDirectory(session);

        Process? process = null;
        try
        {
            var daemonPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "game_master_daemon.ps1");
            process = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = string.Join(
                    " ",
                    "-NoLogo",
                    "-NoProfile",
                    "-ExecutionPolicy Bypass",
                    "-File " + QuoteProcessArgument(daemonPath),
                    "-GameSessionPath " + QuoteProcessArgument(session),
                    "-PollingInterval 5000",
                    "-LogFile " + QuoteProcessArgument(logPath)),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            });
            Assert.NotNull(process);

            var actorTemplatePath = Path.Combine(
                session,
                "game_state",
                "control",
                "gm_context_pack",
                "Templates",
                "ACTOR_REASONING_TEMPLATE.md");
            var turnTemplatePath = Path.Combine(
                session,
                "game_state",
                "control",
                "gm_context_pack",
                "Templates",
                "TURN_OUTPUT_TEMPLATE.md");

            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline && (!File.Exists(actorTemplatePath) || !File.Exists(turnTemplatePath)))
            {
                if (process.HasExited)
                {
                    break;
                }

                Thread.Sleep(100);
            }

            var stdOut = process.HasExited ? process.StandardOutput.ReadToEnd() : string.Empty;
            var stdErr = process.HasExited ? process.StandardError.ReadToEnd() : string.Empty;
            Assert.True(File.Exists(actorTemplatePath), stdErr + stdOut);
            Assert.True(File.Exists(turnTemplatePath), stdErr + stdOut);

            var actorTemplate = File.ReadAllText(actorTemplatePath, Encoding.UTF8);
            var turnTemplate = File.ReadAllText(turnTemplatePath, Encoding.UTF8);
            Assert.Contains("- Ситуация:", actorTemplate, StringComparison.Ordinal);
            Assert.Contains("- Мысли:", actorTemplate, StringComparison.Ordinal);
            Assert.Contains("- Действия:", actorTemplate, StringComparison.Ordinal);
            Assert.Contains("- Ситуация:", turnTemplate, StringComparison.Ordinal);
            Assert.Contains("\"dialogueOptions\": [", turnTemplate, StringComparison.Ordinal);
            Assert.Contains("\"text\":", turnTemplate, StringComparison.Ordinal);
            Assert.Contains("\"inputValue\":", turnTemplate, StringComparison.Ordinal);
            Assert.Contains("\"category\":", turnTemplate, StringComparison.Ordinal);
            Assert.Contains("\"timestamp\"", turnTemplate, StringComparison.Ordinal);
            Assert.DoesNotContain("РЎРё", actorTemplate, StringComparison.Ordinal);
            Assert.DoesNotContain("РњС‹", actorTemplate, StringComparison.Ordinal);
            Assert.DoesNotContain("Р”Рµ", actorTemplate, StringComparison.Ordinal);
        }
        finally
        {
            if (process is { HasExited: false })
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignored */ }
            }

            process?.Dispose();
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_RuntimeGeneratesEveryAdvertisedBootstrapArtifact()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-context-pack-advertised-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        Directory.CreateDirectory(session);

        Process? process = null;
        try
        {
            var daemonPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "game_master_daemon.ps1");
            process = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = string.Join(
                    " ",
                    "-NoLogo",
                    "-NoProfile",
                    "-ExecutionPolicy Bypass",
                    "-File " + QuoteProcessArgument(daemonPath),
                    "-GameSessionPath " + QuoteProcessArgument(session),
                    "-PollingInterval 5000",
                    "-LogFile " + QuoteProcessArgument(logPath)),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            });
            Assert.NotNull(process);

            var contextPack = Path.Combine(session, "game_state", "control", "gm_context_pack");
            var advertised = new[]
            {
                Path.Combine(contextPack, "context_pack_manifest.json"),
                Path.Combine(contextPack, "README.md"),
                Path.Combine(contextPack, "Templates", "TURN_OUTPUT_TEMPLATE.md"),
                Path.Combine(contextPack, "Templates", "VALIDATION_REPAIR_TEMPLATE.md"),
                Path.Combine(contextPack, "Templates", "PROGRESSION_REPORT_TEMPLATE.json"),
                Path.Combine(contextPack, "Templates", "ACTOR_REASONING_TEMPLATE.md"),
                Path.Combine(contextPack, "Templates", "MORTAL_NPC_UPDATE_TEMPLATE.md"),
                Path.Combine(contextPack, "Templates", "MORTAL_FACTION_UPDATE_TEMPLATE.md"),
                Path.Combine(contextPack, "Templates", "MORTAL_LOCATION_TRANSITION_TEMPLATE.md"),
                Path.Combine(contextPack, "Templates", "MORTAL_SKILL_PROGRESSION_TEMPLATE.md"),
                Path.Combine(contextPack, "Templates", "MORTAL_EXPERIENCE_LEVEL_TEMPLATE.md"),
                Path.Combine(contextPack, "Templates", "MORTAL_COMBAT_STATE_TEMPLATE.md"),
                Path.Combine(contextPack, "Templates", "AFTERLIFE_CHRONICLE_TEMPLATE.md"),
                Path.Combine(contextPack, "Templates", "AFTERLIFE_TEMPO_ADVANTAGE_TEMPLATE.json"),
                Path.Combine(contextPack, "Lessons", "GM_EXPERIENCE_LESSONS.md"),
                Path.Combine(contextPack, "Lessons", "GM_EXPERIENCE_LESSONS.json"),
                Path.Combine(contextPack, "Probes", "GM_SAFE_PROBES.md"),
                Path.Combine(contextPack, "Rubrics", "GM_LIVE_TEST_RUBRIC.md"),
                Path.Combine(contextPack, "Rubrics", "GM_LIVE_TEST_RUBRIC.json")
            };

            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline && advertised.Any(path => !File.Exists(path)))
            {
                if (process.HasExited)
                    break;

                Thread.Sleep(100);
            }

            var stdOut = process.HasExited ? process.StandardOutput.ReadToEnd() : string.Empty;
            var stdErr = process.HasExited ? process.StandardError.ReadToEnd() : string.Empty;
            var missing = advertised.Where(path => !File.Exists(path)).ToArray();
            Assert.True(missing.Length == 0, "Missing advertised context-pack files:" + Environment.NewLine + string.Join(Environment.NewLine, missing) + Environment.NewLine + stdErr + stdOut);

            var manifestText = File.ReadAllText(Path.Combine(contextPack, "context_pack_manifest.json"), Encoding.UTF8);
            Assert.Contains("PROGRESSION_REPORT_TEMPLATE.json", manifestText, StringComparison.Ordinal);
            Assert.Contains("MORTAL_SKILL_PROGRESSION_TEMPLATE.md", manifestText, StringComparison.Ordinal);
            Assert.Contains("MORTAL_EXPERIENCE_LEVEL_TEMPLATE.md", manifestText, StringComparison.Ordinal);
            Assert.Contains("MORTAL_COMBAT_STATE_TEMPLATE.md", manifestText, StringComparison.Ordinal);
            Assert.Contains("AFTERLIFE_CHRONICLE_TEMPLATE.md", manifestText, StringComparison.Ordinal);
            Assert.Contains("AFTERLIFE_TEMPO_ADVANTAGE_TEMPLATE.json", manifestText, StringComparison.Ordinal);
            Assert.Contains("GM_LIVE_TEST_RUBRIC.json", manifestText, StringComparison.Ordinal);

            var turnTemplate = File.ReadAllText(Path.Combine(contextPack, "Templates", "TURN_OUTPUT_TEMPLATE.md"), Encoding.UTF8);
            Assert.Contains("- Текущая локация / Current location:", turnTemplate, StringComparison.Ordinal);
            Assert.Contains("For EVERY relevant NPC block, the current-location line is mandatory", turnTemplate, StringComparison.Ordinal);
            Assert.Contains("Only `response` and `timestamp` belong in `output/narrative_response.json`", turnTemplate, StringComparison.Ordinal);
            Assert.Contains("Never put `afterlifeChronicleUpdates` into `output/narrative_response.json`", turnTemplate, StringComparison.Ordinal);
            Assert.Contains("Never place literal PowerShell newline tokens", turnTemplate, StringComparison.Ordinal);

            var actorTemplate = File.ReadAllText(Path.Combine(contextPack, "Templates", "ACTOR_REASONING_TEMPLATE.md"), Encoding.UTF8);
            Assert.Contains("- Текущая локация / Current location:", actorTemplate, StringComparison.Ordinal);
            Assert.Contains("For EVERY relevant NPC block, the current-location line is mandatory", actorTemplate, StringComparison.Ordinal);

            var mortalNpcTemplate = File.ReadAllText(Path.Combine(contextPack, "Templates", "MORTAL_NPC_UPDATE_TEMPLATE.md"), Encoding.UTF8);
            Assert.Contains("NPCsInScene is only for actors physically present in currentLocationData", mortalNpcTemplate, StringComparison.Ordinal);
            Assert.Contains("voices behind a door", mortalNpcTemplate, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("nearbyExitLocationId", mortalNpcTemplate, StringComparison.Ordinal);

            var repairTemplate = File.ReadAllText(Path.Combine(contextPack, "Templates", "VALIDATION_REPAIR_TEMPLATE.md"), Encoding.UTF8);
            Assert.Contains("accepted_turn_output_artifact_repair", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("output/narrative_response.json", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("output/interface_updates.json", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("output/debug_logs.json", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("afterlife_chronicle_string_array_repair", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("persistentConsequences[]", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("openThreads[]", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("do not add `eventDescriptions[]`", repairTemplate, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("afterlife_spiritual_conflict_reward_repair", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("afterlife_entity_profile_scaffold_repair", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("specialArtLearningReceipts", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("guardian_trade_inventory_resolution_repair", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("pending_guardian_trade_request.json", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("Complete-BoeGuardianTradeInventoryRequest", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("guardian.tradeInventory", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("guardian_pending_creation_materialization_repair", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("pendingGuardianCreation", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("UpdateGuardians.create", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("command=create", repairTemplate, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("data=<full canonical Guardian>", repairTemplate, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("UpdateGuardians[]", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("JSON array", repairTemplate, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("canonicalCreateSkeleton", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("allowedEnums", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("pending-only fallback", repairTemplate, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("narrative_response_unknown_field", repairTemplate, StringComparison.Ordinal);
            Assert.Contains("remove the unsupported field from `output/narrative_response.json`", repairTemplate, StringComparison.OrdinalIgnoreCase);

            var afterlifeChronicleTemplate = File.ReadAllText(Path.Combine(contextPack, "Templates", "AFTERLIFE_CHRONICLE_TEMPLATE.md"), Encoding.UTF8);
            Assert.Contains("afterlifeChronicleUpdates[]", afterlifeChronicleTemplate, StringComparison.Ordinal);
            Assert.Contains("Never write `afterlifeChronicleUpdates` into `output/narrative_response.json`", afterlifeChronicleTemplate, StringComparison.Ordinal);
            Assert.Contains("first meeting", afterlifeChronicleTemplate, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("significant Guardian dialogue", afterlifeChronicleTemplate, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("persistentConsequences[]", afterlifeChronicleTemplate, StringComparison.Ordinal);
            Assert.Contains("openThreads[]", afterlifeChronicleTemplate, StringComparison.Ordinal);
            Assert.Contains("never include `eventDescriptions[]`", afterlifeChronicleTemplate, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (process is { HasExited: false })
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignored */ }
            }

            process?.Dispose();
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonTrajectoryLedger_RecordsSuccessfulTurnOutcome()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-trajectory-success-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));
        Directory.CreateDirectory(Path.Combine(session, "output"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "trajectory-session",
                  "requestId": "request-success",
                  "turnNumber": 77,
                  "currentRealm": "Chaos Sea",
                  "playerAction": "I test the compact GM trajectory ledger.",
                  "progressionControl": {
                    "currentRealm": "Chaos Sea"
                  }
                }
                """,
                Encoding.UTF8);
            WriteDaemonPendingTurnSnapshot(session, "trajectory-session", "request-success", 77);
            File.WriteAllText(
                Path.Combine(session, "ready", "turn_complete.json"),
                """
                {
                  "sessionId": "trajectory-session",
                  "requestId": "request-success",
                  "turnNumber": 77,
                  "status": "success",
                  "filesModified": [
                    "output/narrative_response.json"
                  ]
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "output", "narrative_response.json"),
                """
                {
                  "response": "The turn produced player-facing text."
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var ledgerPath = Path.Combine(session, "game_state", "control", "gm_trajectory_ledger.jsonl");
            Assert.True(WaitForFileContaining(ledgerPath, "request-success", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            using var document = JsonDocument.Parse(File.ReadLines(ledgerPath, Encoding.UTF8).Last());
            var record = document.RootElement;
            Assert.Equal("turn", record.GetProperty("kind").GetString());
            Assert.Equal("ordinary", record.GetProperty("mode").GetString());
            Assert.Equal("trajectory-session", record.GetProperty("sessionId").GetString());
            Assert.Equal("request-success", record.GetProperty("turnId").GetString());
            Assert.Equal(77, record.GetProperty("turnNumber").GetInt32());
            Assert.Equal("ChaosSea", record.GetProperty("realm").GetString());
            Assert.Equal("game_state/control/gm_context_pack", record.GetProperty("contextPackPath").GetString());
            Assert.Equal("v1", record.GetProperty("templateVersions").GetProperty("turnOutput").GetString());
            Assert.Equal("preexisting-terminal", record.GetProperty("dispatch").GetProperty("status").GetString());
            Assert.False(record.GetProperty("dispatch").GetProperty("timeout").GetBoolean());
            Assert.Equal("output/narrative_response.json", record.GetProperty("outputFiles")[0].GetString());
            Assert.Equal("accepted", record.GetProperty("validation").GetProperty("status").GetString());
            Assert.Equal(0, record.GetProperty("repair").GetProperty("attempts").GetInt32());
            Assert.True(record.GetProperty("rubric").GetProperty("validTurn").GetBoolean());
            Assert.True(record.GetProperty("rubric").GetProperty("playerFacingOutputPresent").GetBoolean());
            Assert.False(record.GetProperty("rubric").GetProperty("rawWrongRealmWrite").GetBoolean());
            Assert.DoesNotContain("Process turn #77", record.GetRawText(), StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonTrajectoryLedger_BackfillsLiveTestNoteRecordIdsForSameRequest()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-note-link-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));
        Directory.CreateDirectory(Path.Combine(session, "output"));
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "trajectory-session",
                  "requestId": "request-note-link",
                  "turnNumber": 81,
                  "currentRealm": "Chaos Sea",
                  "playerAction": "I test live-test note correlation.",
                  "progressionControl": {
                    "currentRealm": "Chaos Sea"
                  }
                }
                """,
                Encoding.UTF8);
            WriteDaemonPendingTurnSnapshot(session, "trajectory-session", "request-note-link", 81);
            File.WriteAllText(
                Path.Combine(session, "ready", "turn_complete.json"),
                """
                {
                  "sessionId": "trajectory-session",
                  "requestId": "request-note-link",
                  "turnNumber": 81,
                  "status": "success",
                  "filesModified": [
                    "output/narrative_response.json",
                    "game_state/control/gm_live_test_notes.jsonl"
                  ]
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "output", "narrative_response.json"),
                """
                {
                  "response": "The turn produced player-facing text."
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "gm_live_test_notes.jsonl"),
                """
                {"noteId":"note_1","recordId":"unknown","requestId":"request-note-link","turnNumber":81,"realm":"ChaosSea","dimension":"harness_containment","severity":"info","observation":"The GM wrote this before ledger emission.","harnessFollowUp":"Link this note after the trajectory record exists.","issueRef":"#1290","createdAtUtc":"2026-06-29T17:37:20Z"}

                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var ledgerPath = Path.Combine(control, "gm_trajectory_ledger.jsonl");
            Assert.True(WaitForFileContaining(ledgerPath, "request-note-link", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            using var ledgerDocument = JsonDocument.Parse(File.ReadLines(ledgerPath, Encoding.UTF8).Last());
            var recordId = ledgerDocument.RootElement.GetProperty("recordId").GetString();
            Assert.StartsWith("gmtraj_", recordId);

            var notesPath = Path.Combine(control, "gm_live_test_notes.jsonl");
            Assert.True(WaitForFileContaining(notesPath, recordId!, process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));
            var noteLine = File.ReadLines(notesPath, Encoding.UTF8).Single(line => line.Contains("note_1", StringComparison.Ordinal));
            using var noteDocument = JsonDocument.Parse(noteLine);
            Assert.Equal(recordId, noteDocument.RootElement.GetProperty("recordId").GetString());
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonTrajectoryLedger_ResolvesRealmFromSoulStateWhenTurnRequestOmitsRealm()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-trajectory-soul-realm-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));
        Directory.CreateDirectory(Path.Combine(session, "output"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));
        Directory.CreateDirectory(Path.Combine(session, "game_state", "meta"));

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(session, "game_state", "meta", "soul_state.json"),
                """
                {
                  "currentRealm": "Mortal World"
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "trajectory-session",
                  "requestId": "request-soul-realm",
                  "turnNumber": 79,
                  "playerAction": "I test realm fallback from canonical soul state."
                }
                """,
                Encoding.UTF8);
            WriteDaemonPendingTurnSnapshot(session, "trajectory-session", "request-soul-realm", 79);
            File.WriteAllText(
                Path.Combine(session, "ready", "turn_complete.json"),
                """
                {
                  "sessionId": "trajectory-session",
                  "requestId": "request-soul-realm",
                  "turnNumber": 79,
                  "status": "success",
                  "filesModified": [
                    "output/narrative_response.json"
                  ]
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "output", "narrative_response.json"),
                """
                {
                  "response": "The turn produced player-facing text."
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var ledgerPath = Path.Combine(session, "game_state", "control", "gm_trajectory_ledger.jsonl");
            Assert.True(WaitForFileContaining(ledgerPath, "request-soul-realm", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            using var document = JsonDocument.Parse(File.ReadLines(ledgerPath, Encoding.UTF8).Last());
            var record = document.RootElement;
            Assert.Equal("MortalWorld", record.GetProperty("realm").GetString());
            Assert.Equal("soul_state.currentRealm", record.GetProperty("realmResolution").GetProperty("source").GetString());
            Assert.Equal("Mortal World", record.GetProperty("realmResolution").GetProperty("rawValue").GetString());
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonTrajectoryLedger_MarksTurnRejectedWhenCorrelatedRepairRequestExists()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-trajectory-turn-repair-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));
        Directory.CreateDirectory(Path.Combine(session, "output"));
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "trajectory-session",
                  "requestId": "request-needs-repair",
                  "turnNumber": 81,
                  "currentRealm": "Mortal World",
                  "playerAction": "I test terminal success followed by validation repair.",
                  "progressionControl": {
                    "currentRealm": "Mortal World"
                  }
                }
                """,
                Encoding.UTF8);
            WriteDaemonPendingTurnSnapshot(session, "trajectory-session", "request-needs-repair", 81);
            File.WriteAllText(
                Path.Combine(session, "ready", "turn_complete.json"),
                """
                {
                  "sessionId": "trajectory-session",
                  "requestId": "request-needs-repair",
                  "turnNumber": 81,
                  "status": "success",
                  "filesModified": [
                    "output/narrative_response.json"
                  ]
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "output", "narrative_response.json"),
                """
                {
                  "response": "The terminal signal exists, but validation still needs repair."
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "trajectory-session",
                  "requestId": "request-needs-repair",
                  "turnNumber": 81,
                  "currentRealm": "Mortal World",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "location_last_events_timestamp_invalid",
                      "category": "StateConsistency",
                      "section": "Location",
                      "message": "lastEventsDescription uses an invalid timestamp."
                    }
                  ],
                  "harnessRepairPackets": [
                    {
                      "packetId": "repair-location-timestamp"
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var ledgerPath = Path.Combine(control, "gm_trajectory_ledger.jsonl");
            Assert.True(WaitForFileContaining(ledgerPath, "location_last_events_timestamp_invalid", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var turnRecordJson = File.ReadLines(ledgerPath, Encoding.UTF8)
                .Last(line => line.Contains("\"kind\":\"turn\"", StringComparison.Ordinal) &&
                              line.Contains("request-needs-repair", StringComparison.Ordinal));
            using var document = JsonDocument.Parse(turnRecordJson);
            var record = document.RootElement;
            Assert.Equal("rejected", record.GetProperty("validation").GetProperty("status").GetString());
            Assert.Equal("location_last_events_timestamp_invalid", record.GetProperty("validation").GetProperty("issueKinds")[0].GetString());
            Assert.Equal("repair-location-timestamp", record.GetProperty("validation").GetProperty("repairPacketRefs")[0].GetString());
            Assert.Equal(1, record.GetProperty("repair").GetProperty("attempts").GetInt32());
            Assert.Equal("requested", record.GetProperty("repair").GetProperty("status").GetString());
            Assert.False(record.GetProperty("rubric").GetProperty("validTurn").GetBoolean());
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonTrajectoryLedger_UnknownRealmIncludesResolutionReason()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("realmResolution", daemon, StringComparison.Ordinal);
        Assert.Contains("missing_current_realm", daemon, StringComparison.Ordinal);
        Assert.Contains("soul_state.currentRealm", daemon, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonTrajectoryLedger_RecordsValidationRepairRequest()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-trajectory-repair-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        Directory.CreateDirectory(Path.Combine(session, "game_state", "control"));

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(session, "game_state", "control", "validation_repair_request.json"),
                """
                {
                  "sessionId": "trajectory-session",
                  "requestId": "request-repair",
                  "turnNumber": 78,
                  "currentRealm": "Mortal World",
                  "revalidationAttempt": 2,
                  "summaryGroups": [
                    "Inventory state is inconsistent."
                  ],
                  "errors": [
                    {
                      "code": "inventory_item_missing",
                      "category": "StateConsistency",
                      "section": "Inventory",
                      "path": "game_state/inventory/items.json",
                      "jsonPath": "$.items[0].itemId",
                      "message": "Referenced item is missing.",
                      "expected": "Known item id",
                      "actual": "item_missing",
                      "repairHint": "Materialize the item or remove the reference."
                    }
                  ],
                  "harnessRepairPackets": [
                    {
                      "packetId": "repair-packet-1",
                      "targetFiles": [
                        "game_state/inventory/items.json"
                      ]
                    },
                    {
                      "kind": "mortal_bootstrap_materialization_repair",
                      "targetFiles": [
                        "game_state/world/current_location.json",
                        "game_state/world/world_map.json"
                      ]
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var ledgerPath = Path.Combine(session, "game_state", "control", "gm_trajectory_ledger.jsonl");
            Assert.True(WaitForFileContaining(ledgerPath, "request-repair", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            using var document = JsonDocument.Parse(File.ReadLines(ledgerPath, Encoding.UTF8).Last());
            var record = document.RootElement;
            Assert.Equal("repair", record.GetProperty("kind").GetString());
            Assert.Equal("validation_repair", record.GetProperty("mode").GetString());
            Assert.Equal("trajectory-session", record.GetProperty("sessionId").GetString());
            Assert.Equal("request-repair", record.GetProperty("turnId").GetString());
            Assert.Equal(78, record.GetProperty("turnNumber").GetInt32());
            Assert.Equal("MortalWorld", record.GetProperty("realm").GetString());
            Assert.Equal("rejected", record.GetProperty("validation").GetProperty("status").GetString());
            Assert.Equal("inventory_item_missing", record.GetProperty("validation").GetProperty("issueKinds")[0].GetString());
            Assert.Equal("repair-packet-1", record.GetProperty("validation").GetProperty("repairPacketRefs")[0].GetString());
            Assert.Equal("mortal_bootstrap_materialization_repair", record.GetProperty("validation").GetProperty("repairPacketRefs")[1].GetString());
            var diagnostics = record.GetProperty("validation").GetProperty("diagnostics");
            Assert.Equal("inventory_item_missing", diagnostics[0].GetProperty("code").GetString());
            Assert.Equal("StateConsistency", diagnostics[0].GetProperty("category").GetString());
            Assert.Equal("Inventory", diagnostics[0].GetProperty("section").GetString());
            Assert.Equal("game_state/inventory/items.json", diagnostics[0].GetProperty("path").GetString());
            Assert.Equal("$.items[0].itemId", diagnostics[0].GetProperty("jsonPath").GetString());
            Assert.Equal("Referenced item is missing.", diagnostics[0].GetProperty("message").GetString());
            Assert.Equal("Known item id", diagnostics[0].GetProperty("expected").GetString());
            Assert.Equal("item_missing", diagnostics[0].GetProperty("actual").GetString());
            Assert.Equal("Materialize the item or remove the reference.", diagnostics[0].GetProperty("repairHint").GetString());
            var packetDiagnostics = record.GetProperty("validation").GetProperty("repairPacketDiagnostics");
            Assert.Equal("repair-packet-1", packetDiagnostics[0].GetProperty("packetId").GetString());
            Assert.Equal("game_state/inventory/items.json", packetDiagnostics[0].GetProperty("targetFiles")[0].GetString());
            Assert.Equal("mortal_bootstrap_materialization_repair", packetDiagnostics[1].GetProperty("kind").GetString());
            Assert.Equal("game_state/world/current_location.json", packetDiagnostics[1].GetProperty("targetFiles")[0].GetString());
            Assert.Equal(2, record.GetProperty("repair").GetProperty("attempts").GetInt32());
            Assert.Equal("requested", record.GetProperty("repair").GetProperty("status").GetString());
            Assert.False(record.GetProperty("rubric").GetProperty("validTurn").GetBoolean());
            Assert.False(record.GetProperty("rubric").GetProperty("playerFacingOutputPresent").GetBoolean());
            Assert.DoesNotContain("validation_repair_request.json", record.GetRawText(), StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonTrajectoryLedger_IncludesProposalOnlyWorkerEvents()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-trajectory-worker-proposal-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(Path.Combine(session, "input"));
        Directory.CreateDirectory(Path.Combine(session, "ready"));
        Directory.CreateDirectory(Path.Combine(session, "output"));
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(session, "input", "turn_request.json"),
                """
                {
                  "sessionId": "trajectory-session",
                  "requestId": "request-worker-proposal",
                  "turnNumber": 79,
                  "currentRealm": "Mortal World",
                  "playerAction": "I ask the GM to draft a tense scene.",
                  "progressionControl": {
                    "currentRealm": "Mortal World"
                  }
                }
                """,
                Encoding.UTF8);
            WriteDaemonPendingTurnSnapshot(session, "trajectory-session", "request-worker-proposal", 79);
            File.WriteAllText(
                Path.Combine(session, "ready", "turn_complete.json"),
                """
                {
                  "sessionId": "trajectory-session",
                  "requestId": "request-worker-proposal",
                  "turnNumber": 79,
                  "status": "success",
                  "filesModified": [
                    "output/narrative_response.json"
                  ]
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(session, "output", "narrative_response.json"),
                """
                {
                  "response": "The main GM used a worker draft without exposing it directly."
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "gm_worker_audit.jsonl"),
                """
                {"schemaVersion":1,"eventId":"worker_audit_narrative_dispatch","eventType":"task-dispatched","workerId":"narrative_draft_codex","taskId":"worker_task_narrative_0001","timestampUtc":"2099-01-01T00:00:00Z","summary":"Dispatched NarrativeDraft worker task.","details":{"taskType":["narrative-draft"],"responseContract":["worker-proposal-v1"],"allowedProposalPaths":[]}}
                {"schemaVersion":1,"eventId":"worker_audit_narrative_proposal","eventType":"proposal-received","workerId":"narrative_draft_codex","taskId":"worker_task_narrative_0001","proposalId":"worker_proposal_narrative_0001","timestampUtc":"2099-01-01T00:00:01Z","summary":"Drafted scene for main-GM review.","details":{"changedFiles":[]}}
                {"schemaVersion":1,"eventId":"worker_audit_inventory_dispatch","eventType":"task-dispatched","workerId":"inventory_content_codex","taskId":"worker_task_inventory_content_0001","timestampUtc":"2099-01-01T00:00:02Z","summary":"Dispatched inventory-content worker task.","details":{"taskType":["inventory-content"],"responseContract":["worker-proposal-v1"],"allowedProposalPaths":[]}}
                {"schemaVersion":1,"eventId":"worker_audit_inventory_proposal","eventType":"proposal-received","workerId":"inventory_content_codex","taskId":"worker_task_inventory_content_0001","proposalId":"worker_proposal_inventory_content_0001","timestampUtc":"2099-01-01T00:00:03Z","summary":"Prepared item proposals for main-GM review.","details":{"changedFiles":[]}}
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var ledgerPath = Path.Combine(control, "gm_trajectory_ledger.jsonl");
            Assert.True(WaitForFileContaining(ledgerPath, "request-worker-proposal", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            using var document = JsonDocument.Parse(File.ReadLines(ledgerPath, Encoding.UTF8).Last());
            var record = document.RootElement;
            var workerEvents = record.GetProperty("workerEvents").EnumerateArray().ToArray();
            Assert.Contains(workerEvents, workerEvent =>
                workerEvent.GetProperty("eventType").GetString() == "task-dispatched" &&
                workerEvent.GetProperty("workerId").GetString() == "narrative_draft_codex" &&
                workerEvent.GetProperty("taskType").GetString() == "narrative-draft" &&
                workerEvent.GetProperty("proposalOnly").GetBoolean());
            Assert.Contains(workerEvents, workerEvent =>
                workerEvent.GetProperty("eventType").GetString() == "proposal-received" &&
                workerEvent.GetProperty("proposalId").GetString() == "worker_proposal_narrative_0001" &&
                workerEvent.GetProperty("changedFileCount").GetInt32() == 0);
            Assert.Contains(workerEvents, workerEvent =>
                workerEvent.GetProperty("eventType").GetString() == "task-dispatched" &&
                workerEvent.GetProperty("workerId").GetString() == "inventory_content_codex" &&
                workerEvent.GetProperty("taskType").GetString() == "inventory-content" &&
                workerEvent.GetProperty("proposalOnly").GetBoolean());
            Assert.Contains(workerEvents, workerEvent =>
                workerEvent.GetProperty("eventType").GetString() == "proposal-received" &&
                workerEvent.GetProperty("proposalId").GetString() == "worker_proposal_inventory_content_0001" &&
                workerEvent.GetProperty("changedFileCount").GetInt32() == 0);
            Assert.DoesNotContain("Raw WorkerTaskPacket JSON", record.GetRawText(), StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonTrajectoryLedger_IncludesValidationRepairWorkerEvents()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-trajectory-worker-repair-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "trajectory-session",
                  "requestId": "request-worker-repair",
                  "turnNumber": 80,
                  "currentRealm": "Mortal World",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "normalized_weather_missing_description",
                      "category": "StateConsistency",
                      "section": "Weather",
                      "message": "Weather description is missing.",
                      "filePath": "game_state/world/weather.json"
                    }
                  ]
                }
                """,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "gm_worker_audit.jsonl"),
                """
                {"schemaVersion":1,"eventId":"worker_audit_repair_dispatch","eventType":"task-dispatched","workerId":"validation_repair_codex","taskId":"worker_task_validation_repair_0001","timestampUtc":"2099-01-01T00:00:00Z","summary":"Dispatched ValidationRepair worker task.","details":{"taskType":["validation-repair"],"responseContract":["worker-proposal-v1"],"allowedProposalPaths":["game_state/world/weather.json"]}}
                {"schemaVersion":1,"eventId":"worker_audit_repair_applied","eventType":"proposal-applied","workerId":"validation_repair_codex","taskId":"worker_task_validation_repair_0001","proposalId":"worker_proposal_validation_repair_0001","timestampUtc":"2099-01-01T00:00:02Z","summary":"Apply gate decision: Accepted.","details":{"appliedFiles":["game_state/world/weather.json"],"rejectionReasons":[]}}
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var ledgerPath = Path.Combine(control, "gm_trajectory_ledger.jsonl");
            Assert.True(WaitForFileContaining(ledgerPath, "request-worker-repair", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            using var document = JsonDocument.Parse(File.ReadLines(ledgerPath, Encoding.UTF8).Last());
            var record = document.RootElement;
            var workerEvents = record.GetProperty("workerEvents").EnumerateArray().ToArray();
            Assert.Contains(workerEvents, workerEvent =>
                workerEvent.GetProperty("eventType").GetString() == "task-dispatched" &&
                workerEvent.GetProperty("taskType").GetString() == "validation-repair" &&
                workerEvent.GetProperty("allowedProposalPathCount").GetInt32() == 1 &&
                !workerEvent.GetProperty("proposalOnly").GetBoolean());
            Assert.Contains(workerEvents, workerEvent =>
                workerEvent.GetProperty("eventType").GetString() == "proposal-applied" &&
                workerEvent.GetProperty("proposalId").GetString() == "worker_proposal_validation_repair_0001" &&
                workerEvent.GetProperty("appliedFileCount").GetInt32() == 1);
            var diagnostics = record.GetProperty("validation").GetProperty("diagnostics");
            Assert.Equal("normalized_weather_missing_description", diagnostics[0].GetProperty("code").GetString());
            Assert.Equal("game_state/world/weather.json", diagnostics[0].GetProperty("path").GetString());
            Assert.Equal("Weather description is missing.", diagnostics[0].GetProperty("message").GetString());
            Assert.DoesNotContain("validation_repair_request.json", record.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_RendersBoundedRelevantExperienceLessons()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-experience-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            var ledgerPath = Path.Combine(control, "gm_trajectory_ledger.jsonl");
            var ledgerLines = Enumerable.Range(1, 7)
                .Select(i => $$"""
                    {"recordId":"gmtraj_relevant_{{i}}","kind":"repair","sessionId":"prior","turnId":"repair-{{i}}","requestId":"repair-{{i}}","turnNumber":{{i}},"realm":"ChaosSea","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1","actorReasoning":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"clipboard"},"validation":{"status":"accepted","issueKinds":["actor_reasoning_missing"],"repairPacketRefs":["packet-{{i}}"]},"repair":{"attempts":{{i}},"status":"accepted"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":true,"playerFacingOutputPresent":true,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-06-26T10:0{{i}}:00Z"}
                    """.Trim())
                .Append("""
                    {"recordId":"gmtraj_rejected_same_issue","kind":"repair","sessionId":"prior","turnId":"repair-rejected","requestId":"repair-rejected","turnNumber":89,"realm":"ChaosSea","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1","actorReasoning":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"clipboard"},"validation":{"status":"rejected","issueKinds":["actor_reasoning_missing"],"repairPacketRefs":["packet-rejected"]},"repair":{"attempts":1,"status":"requested"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":false,"playerFacingOutputPresent":false,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-06-26T10:30:00Z"}
                    """.Trim())
                .Append("""
                    {"recordId":"gmtraj_irrelevant_mortal","kind":"repair","sessionId":"prior","turnId":"repair-mortal","requestId":"repair-mortal","turnNumber":90,"realm":"MortalWorld","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"clipboard"},"validation":{"status":"rejected","issueKinds":["inventory_item_missing"],"repairPacketRefs":["packet-mortal"]},"repair":{"attempts":1,"status":"requested"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":false,"playerFacingOutputPresent":false,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-06-26T09:00:00Z"}
                    """.Trim());
            File.WriteAllText(ledgerPath, string.Join(Environment.NewLine, ledgerLines) + Environment.NewLine, Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "current-session",
                  "requestId": "current-repair",
                  "turnNumber": 100,
                  "currentRealm": "Chaos Sea",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "actor_reasoning_missing",
                      "category": "StateConsistency",
                      "section": "DebugLogs",
                      "message": "Actor reasoning is missing."
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsJsonPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.json");
            Assert.True(WaitForFileContaining(lessonsJsonPath, "actor_reasoning_missing", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            using var document = JsonDocument.Parse(File.ReadAllText(lessonsJsonPath, Encoding.UTF8));
            var rootElement = document.RootElement;
            Assert.Equal(5, rootElement.GetProperty("lessons").GetArrayLength());
            Assert.Equal("ChaosSea", rootElement.GetProperty("query").GetProperty("realm").GetString());
            Assert.Equal("validation_repair", rootElement.GetProperty("query").GetProperty("mode").GetString());
            Assert.Equal("actor_reasoning_missing", rootElement.GetProperty("query").GetProperty("issueKinds")[0].GetString());
            Assert.DoesNotContain("inventory_item_missing", rootElement.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain("gmtraj_rejected_same_issue", rootElement.GetRawText(), StringComparison.Ordinal);
            Assert.Contains("accepted prior repair outcomes", rootElement.GetProperty("guidance").GetString(), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("validators and current templates remain authoritative", rootElement.GetProperty("guidance").GetString(), StringComparison.OrdinalIgnoreCase);

            var firstLesson = rootElement.GetProperty("lessons")[0];
            Assert.Equal("actor_reasoning_missing", firstLesson.GetProperty("match").GetProperty("issueKinds")[0].GetString());
            Assert.Equal("ACTOR_REASONING_TEMPLATE.md", firstLesson.GetProperty("preferredHarnessSurface").GetString());
            Assert.Equal("v1", firstLesson.GetProperty("versions").GetProperty("template").GetString());
            Assert.DoesNotContain("Process turn #", firstLesson.GetRawText(), StringComparison.Ordinal);

            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "GM Experience Lessons", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));
            var readmePath = Path.Combine(control, "gm_context_pack", "README.md");
            Assert.True(WaitForFileContaining(readmePath, "GM_EXPERIENCE_LESSONS", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));
            var readme = File.ReadAllText(readmePath, Encoding.UTF8);
            Assert.Contains("GM_EXPERIENCE_LESSONS", readme, StringComparison.Ordinal);
            Assert.Contains("hints", readme, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_RendersIdleNoOutputHarnessLesson()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-idle-no-output-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(control, "gm_trajectory_ledger.jsonl"),
                """
                {"recordId":"gmtraj_first_mortal_idle_no_output","kind":"turn","sessionId":"prior","turnId":"idle-no-output","requestId":"idle-no-output","turnNumber":24,"realm":"MortalWorld","mode":"ordinary","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","mortalLocation":"v1","mortalNpc":"v1"},"outputFiles":[],"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"sent"},"validation":{"status":"rejected","issueKinds":[],"diagnostics":[]},"repair":{"attempts":0,"status":"none"},"workerEvents":[],"rollbackEvents":[],"terminal":{"kind":"error","signalPath":"ready/turn_error.json"},"rubric":{"validTurn":false,"playerFacingOutputPresent":false,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":"gm_bridge_idle_without_terminal_signal"},"createdAt":"2026-07-03T17:37:55Z"}
                """.Trim() + Environment.NewLine,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "gm_bridge_idle_without_terminal_signal", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var markdown = File.ReadAllText(lessonsMarkdownPath, Encoding.UTF8);
            Assert.Contains("actionable prior harness failures", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("FIRST MORTAL BOOTSTRAP OUTPUT CHECKLIST", markdown, StringComparison.Ordinal);
            Assert.Contains("mortal_bootstrap_scaffold.json", markdown, StringComparison.Ordinal);
            Assert.Contains("Complete-BoeTurn", markdown, StringComparison.Ordinal);

            var lessonsJsonPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.json");
            using var document = JsonDocument.Parse(File.ReadAllText(lessonsJsonPath, Encoding.UTF8));
            var lesson = document.RootElement.GetProperty("lessons")[0];
            Assert.Equal("TURN_OUTPUT_TEMPLATE.md", lesson.GetProperty("preferredHarnessSurface").GetString());
            Assert.Contains("gm_bridge_idle_without_terminal_signal", lesson.GetProperty("match").GetProperty("issueKinds")[0].GetString(), StringComparison.Ordinal);
            Assert.Contains("FIRST MORTAL BOOTSTRAP OUTPUT CHECKLIST", lesson.GetProperty("acceptedFix").GetString(), StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_RendersActionableMortalNpcPersistenceLesson()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-mortal-npc-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            var ledgerPath = Path.Combine(control, "gm_trajectory_ledger.jsonl");
            File.WriteAllText(
                ledgerPath,
                """
                {"recordId":"gmtraj_mortal_npc_fix","kind":"repair","sessionId":"prior","turnId":"repair-npc","requestId":"repair-npc","turnNumber":2,"realm":"MortalWorld","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1","actorReasoning":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"clipboard"},"validation":{"status":"accepted","issueKinds":["mortal_relevant_actor_missing_persistence"],"repairPacketRefs":[]},"repair":{"attempts":1,"status":"accepted"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":true,"playerFacingOutputPresent":true,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-06-26T10:01:00Z"}
                """.Trim() + Environment.NewLine,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "current-session",
                  "requestId": "current-repair",
                  "turnNumber": 3,
                  "currentRealm": "Mortal World",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "mortal_relevant_actor_missing_persistence",
                      "category": "StateConsistency",
                      "section": "npc_scope",
                      "message": "Mortal World relevant actor has no persistent NPC surface."
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "mortal_relevant_actor_missing_persistence", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var markdown = File.ReadAllText(lessonsMarkdownPath, Encoding.UTF8);
            Assert.Contains("UpdateNPCs", markdown, StringComparison.Ordinal);
            Assert.Contains("NPCsInScene", markdown, StringComparison.Ordinal);
            Assert.Contains("Actors outside scope", markdown, StringComparison.Ordinal);
            Assert.Contains("background-only", markdown, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_RoutesMortalFactionIdentityLessonsToFactionTemplate()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-mortal-faction-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            var ledgerPath = Path.Combine(control, "gm_trajectory_ledger.jsonl");
            File.WriteAllText(
                ledgerPath,
                """
                {"recordId":"gmtraj_mortal_faction_fix","kind":"repair","sessionId":"prior","turnId":"repair-faction","requestId":"repair-faction","turnNumber":5,"realm":"MortalWorld","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"clipboard"},"validation":{"status":"accepted","issueKinds":["faction_full_object_unknown_faction_id","canonical_faction_sidecar_unknown_faction_id"],"repairPacketRefs":["faction_identity_repair"]},"repair":{"attempts":1,"status":"accepted"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":true,"playerFacingOutputPresent":true,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-06-28T10:01:00Z"}
                """.Trim() + Environment.NewLine,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "current-session",
                  "requestId": "current-repair",
                  "turnNumber": 6,
                  "currentRealm": "Mortal World",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "faction_full_object_unknown_faction_id",
                      "category": "StateConsistency",
                      "section": "Factions",
                      "message": "Full faction object references an unknown permanent factionId."
                    },
                    {
                      "code": "canonical_faction_sidecar_unknown_faction_id",
                      "category": "StateConsistency",
                      "section": "Factions",
                      "message": "Canonical sidecar references an unknown faction."
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "faction_full_object_unknown_faction_id", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var markdown = File.ReadAllText(lessonsMarkdownPath, Encoding.UTF8);
            Assert.Contains("MORTAL_FACTION_UPDATE_TEMPLATE.md", markdown, StringComparison.Ordinal);
            Assert.Contains("missing faction", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("sidecar", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("MORTAL_NPC_UPDATE_TEMPLATE.md", markdown, StringComparison.Ordinal);

            var lessonsJsonPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.json");
            using var document = JsonDocument.Parse(File.ReadAllText(lessonsJsonPath, Encoding.UTF8));
            var lesson = document.RootElement.GetProperty("lessons")[0];
            Assert.Equal("MORTAL_FACTION_UPDATE_TEMPLATE.md", lesson.GetProperty("preferredHarnessSurface").GetString());
            Assert.Contains("existing canonical factionId", lesson.GetProperty("acceptedFix").GetString(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_RoutesMortalLocationTransitionLessonsToLocationTemplate()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-mortal-location-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(control, "gm_trajectory_ledger.jsonl"),
                """
                {"recordId":"gmtraj_mortal_location_fix","kind":"repair","sessionId":"prior","turnId":"repair-location","requestId":"repair-location","turnNumber":6,"realm":"MortalWorld","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"clipboard"},"validation":{"status":"accepted","issueKinds":["current_location_unknown_location_id","npc_unknown_current_location_id","world_map_new_location_coordinates_duplicate_same_turn"],"repairPacketRefs":["mortal_location_transition_repair"]},"repair":{"attempts":1,"status":"accepted"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":true,"playerFacingOutputPresent":true,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-06-28T10:02:00Z"}
                """.Trim() + Environment.NewLine,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "current-session",
                  "requestId": "current-repair",
                  "turnNumber": 7,
                  "currentRealm": "Mortal World",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "current_location_unknown_location_id",
                      "category": "StateConsistency",
                      "section": "WorldMap",
                      "message": "Current location references an unknown location id."
                    },
                    {
                      "code": "world_map_new_location_coordinates_duplicate_same_turn",
                      "category": "StateConsistency",
                      "section": "WorldMap",
                      "message": "Two same-turn locations use duplicate coordinates."
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "current_location_unknown_location_id", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var markdown = File.ReadAllText(lessonsMarkdownPath, Encoding.UTF8);
            Assert.Contains("MORTAL_LOCATION_TRANSITION_TEMPLATE.md", markdown, StringComparison.Ordinal);
            Assert.Contains("world_map", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Names, coordinates, aliases", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("full-turn resubmission", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("MORTAL_NPC_UPDATE_TEMPLATE.md", markdown, StringComparison.Ordinal);

            var lessonsJsonPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.json");
            using var document = JsonDocument.Parse(File.ReadAllText(lessonsJsonPath, Encoding.UTF8));
            var lesson = document.RootElement.GetProperty("lessons")[0];
            Assert.Equal("MORTAL_LOCATION_TRANSITION_TEMPLATE.md", lesson.GetProperty("preferredHarnessSurface").GetString());
            Assert.Contains("current_scene_creation", lesson.GetProperty("acceptedFix").GetString(), StringComparison.Ordinal);
            Assert.Contains("world_map_creation", lesson.GetProperty("acceptedFix").GetString(), StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_RoutesMortalWorldMapAdjacencyLessonsToLocationTemplate()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-mortal-map-adjacency-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(control, "gm_trajectory_ledger.jsonl"),
                """
                {"recordId":"gmtraj_mortal_map_adjacency_fix","kind":"repair","sessionId":"prior","turnId":"repair-map-adjacency","requestId":"repair-map-adjacency","turnNumber":6,"realm":"MortalWorld","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"clipboard"},"validation":{"status":"accepted","issueKinds":["world_map_adjacency_unknown_target"],"repairPacketRefs":["mortal_world_map_adjacency_repair"]},"repair":{"attempts":1,"status":"accepted"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":true,"playerFacingOutputPresent":true,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-07-02T08:12:00Z"}
                """.Trim() + Environment.NewLine,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "current-session",
                  "requestId": "current-repair",
                  "turnNumber": 7,
                  "currentRealm": "Mortal World",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "world_map_adjacency_unknown_target",
                      "category": "StateConsistency",
                      "section": "WorldMap",
                      "message": "World map adjacency points to an unknown target location."
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "world_map_adjacency_unknown_target", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var markdown = File.ReadAllText(lessonsMarkdownPath, Encoding.UTF8);
            Assert.Contains("MORTAL_LOCATION_TRANSITION_TEMPLATE.md", markdown, StringComparison.Ordinal);
            Assert.Contains("exact permanent locationId/linkId", markdown, StringComparison.Ordinal);
            Assert.Contains("Names, coordinates, aliases", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("VALIDATION_REPAIR_TEMPLATE.md", markdown, StringComparison.Ordinal);

            var lessonsJsonPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.json");
            using var document = JsonDocument.Parse(File.ReadAllText(lessonsJsonPath, Encoding.UTF8));
            var lesson = document.RootElement.GetProperty("lessons")[0];
            Assert.Equal("MORTAL_LOCATION_TRANSITION_TEMPLATE.md", lesson.GetProperty("preferredHarnessSurface").GetString());
            Assert.Contains("world_map_link_creation", lesson.GetProperty("acceptedFix").GetString(), StringComparison.Ordinal);
            Assert.Contains("knownExits and adjacencyMap are client-derived", lesson.GetProperty("acceptedFix").GetString(), StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_MortalItemDurabilityLessonsNamePercentageString()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-mortal-item-durability-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(control, "gm_trajectory_ledger.jsonl"),
                """
                {"recordId":"gmtraj_mortal_item_durability_fix","kind":"repair","sessionId":"prior","turnId":"repair-durability","requestId":"repair-durability","turnNumber":3,"realm":"MortalWorld","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"clipboard"},"validation":{"status":"accepted","issueKinds":["validation_error"],"diagnostics":[{"code":"validation_error","category":"StateConsistency","path":"game_state/inventory/items.json.items[0].durability","message":"durability должен быть percentage string"}],"repairPacketRefs":["mortal_bootstrap_materialization_repair"]},"repair":{"attempts":1,"status":"accepted"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":true,"playerFacingOutputPresent":true,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-07-01T04:58:21Z"}
                """.Trim() + Environment.NewLine,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "current-session",
                  "requestId": "current-repair",
                  "turnNumber": 4,
                  "currentRealm": "Mortal World",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "validation_error",
                      "category": "StateConsistency",
                      "path": "game_state/inventory/items.json.items[0].durability",
                      "message": "durability должен быть percentage string"
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "validation_error", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var markdown = File.ReadAllText(lessonsMarkdownPath, Encoding.UTF8);
            Assert.Contains("durability", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("percentage string", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("100%", markdown, StringComparison.Ordinal);
            Assert.Contains("VALIDATION_REPAIR_TEMPLATE.md", markdown, StringComparison.Ordinal);

            var lessonsJsonPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.json");
            using var document = JsonDocument.Parse(File.ReadAllText(lessonsJsonPath, Encoding.UTF8));
            var lesson = document.RootElement.GetProperty("lessons")[0];
            Assert.Equal("VALIDATION_REPAIR_TEMPLATE.md", lesson.GetProperty("preferredHarnessSurface").GetString());
            Assert.Contains("durability", lesson.GetProperty("acceptedFix").GetString(), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("100%", lesson.GetProperty("acceptedFix").GetString(), StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_MortalItemJournalEntriesLessonsNameStringArray()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-mortal-item-journal-entries-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(control, "gm_trajectory_ledger.jsonl"),
                """
                {"recordId":"gmtraj_mortal_item_journal_fix","kind":"repair","sessionId":"prior","turnId":"repair-journal","requestId":"repair-journal","turnNumber":3,"realm":"MortalWorld","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"clipboard"},"validation":{"status":"accepted","issueKinds":["invalid_string_array_item"],"diagnostics":[{"code":"invalid_string_array_item","category":"StateConsistency","path":"game_state/inventory/items.json.items[0].journalEntries[0]","message":"Элемент должен быть непустой строкой","expected":"non-empty string","actual":"Object","repairHint":"Исправь элемент массива до непустой строки."}],"repairPacketRefs":["mortal_bootstrap_materialization_repair"]},"repair":{"attempts":1,"status":"accepted"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":true,"playerFacingOutputPresent":true,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-07-01T06:43:56Z"}
                """.Trim() + Environment.NewLine,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "current-session",
                  "requestId": "current-repair",
                  "turnNumber": 4,
                  "currentRealm": "Mortal World",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "invalid_string_array_item",
                      "category": "StateConsistency",
                      "path": "game_state/inventory/items.json.items[0].journalEntries[0]",
                      "message": "Элемент должен быть непустой строкой",
                      "expected": "non-empty string",
                      "actual": "Object",
                      "repairHint": "Исправь элемент массива до непустой строки."
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "invalid_string_array_item", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var markdown = File.ReadAllText(lessonsMarkdownPath, Encoding.UTF8);
            Assert.Contains("journalEntries", markdown, StringComparison.Ordinal);
            Assert.Contains("array of non-empty strings", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("not objects", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("VALIDATION_REPAIR_TEMPLATE.md", markdown, StringComparison.Ordinal);

            var lessonsJsonPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.json");
            using var document = JsonDocument.Parse(File.ReadAllText(lessonsJsonPath, Encoding.UTF8));
            var lesson = document.RootElement.GetProperty("lessons")[0];
            Assert.Equal("VALIDATION_REPAIR_TEMPLATE.md", lesson.GetProperty("preferredHarnessSurface").GetString());
            Assert.Contains("journalEntries", lesson.GetProperty("acceptedFix").GetString(), StringComparison.Ordinal);
            Assert.Contains("non-empty strings", lesson.GetProperty("acceptedFix").GetString(), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("not objects", lesson.GetProperty("acceptedFix").GetString(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_NarrativeResponseUnknownFieldLessonsNameAfterlifeChronicleSurface()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-narrative-response-unknown-field-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(control, "gm_trajectory_ledger.jsonl"),
                """
                {"recordId":"gmtraj_afterlife_chronicle_wrong_output_file","kind":"repair","sessionId":"prior","turnId":"repair-narrative-response","requestId":"repair-narrative-response","turnNumber":6,"realm":"ChaosSea","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"clipboard"},"validation":{"status":"accepted","issueKinds":["narrative_response_unknown_field"],"diagnostics":[{"code":"narrative_response_unknown_field","category":"OutputArtifact","path":"output/narrative_response.json.afterlifeChronicleUpdates","message":"output/narrative_response.json contains unsupported field afterlifeChronicleUpdates","expected":"response | timestamp","actual":"afterlifeChronicleUpdates"}],"repairPacketRefs":["accepted_turn_output_artifact_repair"]},"repair":{"attempts":1,"status":"accepted"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":true,"playerFacingOutputPresent":true,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-07-01T08:21:00Z"}
                """.Trim() + Environment.NewLine,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "current-session",
                  "requestId": "current-repair",
                  "turnNumber": 7,
                  "currentRealm": "Chaos Sea",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "narrative_response_unknown_field",
                      "category": "OutputArtifact",
                      "path": "output/narrative_response.json.afterlifeChronicleUpdates",
                      "message": "output/narrative_response.json contains unsupported field afterlifeChronicleUpdates",
                      "expected": "response | timestamp",
                      "actual": "afterlifeChronicleUpdates"
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "narrative_response_unknown_field", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var markdown = File.ReadAllText(lessonsMarkdownPath, Encoding.UTF8);
            Assert.Contains("output/narrative_response.json", markdown, StringComparison.Ordinal);
            Assert.Contains("response", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("timestamp", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("afterlifeChronicleUpdates", markdown, StringComparison.Ordinal);
            Assert.Contains("AFTERLIFE_CHRONICLE_TEMPLATE.md", markdown, StringComparison.Ordinal);

            var lessonsJsonPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.json");
            using var document = JsonDocument.Parse(File.ReadAllText(lessonsJsonPath, Encoding.UTF8));
            var lesson = document.RootElement.GetProperty("lessons")[0];
            Assert.Equal("AFTERLIFE_CHRONICLE_TEMPLATE.md", lesson.GetProperty("preferredHarnessSurface").GetString());
            Assert.Contains("output/narrative_response.json", lesson.GetProperty("acceptedFix").GetString(), StringComparison.Ordinal);
            Assert.Contains("afterlifeChronicleUpdates", lesson.GetProperty("acceptedFix").GetString(), StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_GenericOutputArtifactLessonsNameTurnOutputTemplateForOrdinaryTurns()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-generic-output-artifact-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        var input = Path.Combine(session, "input");
        Directory.CreateDirectory(control);
        Directory.CreateDirectory(input);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(control, "gm_trajectory_ledger.jsonl"),
                """
                {"recordId":"gmtraj_mortal_generic_output_envelope","kind":"repair","sessionId":"prior","turnId":"repair-output-envelope","requestId":"repair-output-envelope","turnNumber":25,"realm":"MortalWorld","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"sent"},"validation":{"status":"accepted","issueKinds":["narrative_response_unknown_field","narrative_response_missing_timestamp","missing_gm_thoughts","debug_logs_unknown_field","debug_logs_missing_timestamp","interface_updates_missing_payload","interface_updates_unknown_field","interface_updates_missing_timestamp"],"diagnostics":[{"code":"narrative_response_unknown_field","category":"OutputArtifact","path":"output/narrative_response.json.checks","message":"output/narrative_response.json contains unsupported field checks","expected":"response | timestamp","actual":"checks"},{"code":"missing_gm_thoughts","category":"OutputArtifact","path":"output/debug_logs.json.gm_thoughts_markdown","message":"output/debug_logs.json missing gm_thoughts_markdown","expected":"gm_thoughts_markdown | timestamp","actual":"missing"},{"code":"interface_updates_missing_payload","category":"OutputArtifact","path":"output/interface_updates.json.payload","message":"output/interface_updates.json missing payload","expected":"payload | timestamp","actual":"missing"}],"repairPacketRefs":["accepted_turn_output_artifact_repair"]},"repair":{"attempts":1,"status":"accepted"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":true,"playerFacingOutputPresent":true,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-07-03T18:10:00Z"}
                """.Trim() + Environment.NewLine,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(input, "turn_request.json"),
                """
                {
                  "sessionId": "current-session",
                  "requestId": "current-turn",
                  "turnNumber": 26,
                  "currentRealm": "Mortal World",
                  "playerAction": "Continue the mortal scene.",
                  "progressionControl": {
                    "currentRealm": "Mortal World"
                  }
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "narrative_response_unknown_field", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var markdown = File.ReadAllText(lessonsMarkdownPath, Encoding.UTF8);
            Assert.Contains("TURN_OUTPUT_TEMPLATE.md", markdown, StringComparison.Ordinal);
            Assert.Contains("output/narrative_response.json", markdown, StringComparison.Ordinal);
            Assert.Contains("response", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("timestamp", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("gm_thoughts_markdown", markdown, StringComparison.Ordinal);
            Assert.Contains("interface_updates.json", markdown, StringComparison.Ordinal);

            var lessonsJsonPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.json");
            using var document = JsonDocument.Parse(File.ReadAllText(lessonsJsonPath, Encoding.UTF8));
            var lesson = document.RootElement.GetProperty("lessons")[0];
            Assert.Equal("TURN_OUTPUT_TEMPLATE.md", lesson.GetProperty("preferredHarnessSurface").GetString());
            var acceptedFix = lesson.GetProperty("acceptedFix").GetString() ?? string.Empty;
            Assert.Contains("output/narrative_response.json", acceptedFix, StringComparison.Ordinal);
            Assert.Contains("gm_thoughts_markdown", acceptedFix, StringComparison.Ordinal);
            Assert.Contains("interface_updates.json", acceptedFix, StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_StaleOutputArtifactLessonsNameOutputArtifactRepairTemplate()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-stale-output-artifact-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(control, "gm_trajectory_ledger.jsonl"),
                """
                {"recordId":"gmtraj_stale_player_facing_output","kind":"repair","sessionId":"prior","turnId":"repair-stale-output","requestId":"repair-stale-output","turnNumber":12,"realm":"ChaosSea","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"sent"},"validation":{"status":"accepted","issueKinds":["accepted_turn_stale_player_facing_output_after_canonical_repair"],"diagnostics":[{"code":"accepted_turn_stale_player_facing_output_after_canonical_repair","category":"ProtocolViolation","path":"output/narrative_response.json","message":"output/narrative_response.json was written before canonical validation repair","expected":"fresh output after canonical repair","actual":"stale output"}],"repairPacketRefs":["accepted_turn_output_artifact_repair"]},"repair":{"attempts":5,"status":"accepted"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":true,"playerFacingOutputPresent":true,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":true,"missingHarnessTool":"output_only_repair_template"},"createdAt":"2026-07-04T16:20:00Z"}
                """.Trim() + Environment.NewLine,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "current-session",
                  "requestId": "current-repair",
                  "turnNumber": 13,
                  "currentRealm": "Chaos Sea",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "accepted_turn_stale_player_facing_output_after_canonical_repair",
                      "category": "ProtocolViolation",
                      "section": "PlayerFacingOutput",
                      "path": "output/narrative_response.json",
                      "message": "output/narrative_response.json was written before canonical validation repair",
                      "expected": "fresh output after canonical repair",
                      "actual": "stale output"
                    }
                  ],
                  "harnessRepairPackets": [
                    {
                      "kind": "accepted_turn_output_artifact_repair",
                      "targetFiles": [
                        "output/narrative_response.json",
                        "output/interface_updates.json"
                      ]
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "accepted_turn_stale_player_facing_output_after_canonical_repair", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var markdown = File.ReadAllText(lessonsMarkdownPath, Encoding.UTF8);
            Assert.Contains("OUTPUT_ARTIFACT_REPAIR_TEMPLATE.md", markdown, StringComparison.Ordinal);
            Assert.Contains("output/narrative_response.json", markdown, StringComparison.Ordinal);
            Assert.Contains("output/interface_updates.json", markdown, StringComparison.Ordinal);

            var lessonsJsonPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.json");
            using var document = JsonDocument.Parse(File.ReadAllText(lessonsJsonPath, Encoding.UTF8));
            var lesson = document.RootElement.GetProperty("lessons")[0];
            Assert.Equal("OUTPUT_ARTIFACT_REPAIR_TEMPLATE.md", lesson.GetProperty("preferredHarnessSurface").GetString());
            var acceptedFix = lesson.GetProperty("acceptedFix").GetString() ?? string.Empty;
            Assert.Contains("output-only", acceptedFix, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("output/interface_updates.json", acceptedFix, StringComparison.Ordinal);
            Assert.Contains("do not touch canonical", acceptedFix, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_OutputArtifactRepairTemplateGivesNarrowRepairFlow()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-output-artifact-template-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            process = StartDaemon(session, logPath);

            var templatePath = Path.Combine(control, "gm_context_pack", "Templates", "OUTPUT_ARTIFACT_REPAIR_TEMPLATE.md");
            Assert.True(WaitForFileContaining(templatePath, "Output-only accepted turn repair", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var template = File.ReadAllText(templatePath, Encoding.UTF8);
            Assert.Contains("validation_repair_request.json", template, StringComparison.Ordinal);
            Assert.Contains("output/narrative_response.json", template, StringComparison.Ordinal);
            Assert.Contains("output/interface_updates.json", template, StringComparison.Ordinal);
            Assert.Contains("output/debug_logs.json", template, StringComparison.Ordinal);
            Assert.Contains("Do not touch canonical game_state files", template, StringComparison.Ordinal);
            Assert.Contains("Complete-BoeValidationRepair", template, StringComparison.Ordinal);
            Assert.Contains("narrative_response_technical_repair_leak", template, StringComparison.Ordinal);
            Assert.Contains("Never mention", template, StringComparison.Ordinal);
            Assert.Contains("JSON, validation, repair, canonical state, arrays", template, StringComparison.Ordinal);
            Assert.Contains("A file absent from targetFiles must not be rewritten", template, StringComparison.Ordinal);
            Assert.Contains("preserve its full Actor Brain", template, StringComparison.Ordinal);
            Assert.Contains("NPCJournals[].journalEntries[]", template, StringComparison.Ordinal);
            Assert.Contains("guardianThoughtJournalUpdates", template, StringComparison.Ordinal);
            Assert.Contains("residentThoughtJournalUpdates", template, StringComparison.Ordinal);
            Assert.Contains("ledger/progressionLedger", template, StringComparison.Ordinal);
            Assert.Contains("shiningFactionChronicleUpdates", template, StringComparison.Ordinal);
            Assert.Contains("do not invent an actor", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("strictly newer", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("original canonical target set", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("equal timestamps are stale", template, StringComparison.OrdinalIgnoreCase);

            var daemon = File.ReadAllText(Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "game_master_daemon.ps1"), Encoding.UTF8);
            Assert.Contains("$script:CompactOutputArtifactRepairTemplatePath", daemon, StringComparison.Ordinal);
            Assert.Contains("accepted_turn_output_artifact_repair", daemon, StringComparison.Ordinal);
            Assert.Contains("You MUST read '$($script:CompactOutputArtifactRepairTemplatePath)'", daemon, StringComparison.Ordinal);
            Assert.Contains("narrative_response_technical_repair_leak", daemon, StringComparison.Ordinal);
            Assert.Contains("Test-GmValidationRepairArtifactWritingStall", daemon, StringComparison.Ordinal);
            Assert.Contains("gm_validation_repair_artifact_stall", daemon, StringComparison.Ordinal);
            Assert.Contains("strictly newer", daemon, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("original canonical target set", daemon, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonSource_ValidationRepairWatchClearsWhenRequestIsGoneOrChanged()
    {
        var daemon = File.ReadAllText(Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "game_master_daemon.ps1"), Encoding.UTF8);

        Assert.Contains("Test-GmValidationRepairWatchStillCurrent", daemon, StringComparison.Ordinal);
        Assert.Contains("validation repair request disappeared or changed; clearing artifact watch", daemon, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Test-Path $RepairRequestFile", daemon, StringComparison.Ordinal);
        Assert.Contains("requestId", daemon, StringComparison.Ordinal);
        Assert.Contains("revalidationAttempt", daemon, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonSource_ValidationRepairArtifactWatchTreatsBridgeOutputAsProgress()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var functionBlock = ExtractFunctionBlock(daemon, "function Test-GmValidationRepairArtifactWritingStall");

        Assert.Contains("Get-GmBridgeDiagnosticsSnapshot", functionBlock, StringComparison.Ordinal);
        Assert.Contains("outputVersion", functionBlock, StringComparison.Ordinal);
        Assert.Contains("lastBridgeOutputVersion", functionBlock, StringComparison.Ordinal);
        Assert.Contains("lastProgressUtc = $now", functionBlock, StringComparison.Ordinal);

        var outputVersionIndex = functionBlock.IndexOf("outputVersion", StringComparison.Ordinal);
        var stallIndex = functionBlock.IndexOf("$isStalled = (", StringComparison.Ordinal);
        Assert.True(outputVersionIndex >= 0, "Expected validation-repair stall watch to read bridge output version.");
        Assert.True(stallIndex > outputVersionIndex, "Expected bridge output progress to refresh lastProgressUtc before stall is calculated.");
    }

    [Fact]
    public void DaemonContextPack_AfterlifeConflictRewardLessonsNameRewardRepair()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-afterlife-reward-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(control, "gm_trajectory_ledger.jsonl"),
                """
                {"recordId":"gmtraj_afterlife_reward_not_allowed","kind":"repair","sessionId":"prior","turnId":"repair-afterlife-reward","requestId":"repair-afterlife-reward","turnNumber":9,"realm":"ChaosSea","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"clipboard"},"validation":{"status":"accepted","issueKinds":["afterlife_conflict_reward_not_allowed"],"diagnostics":[{"code":"afterlife_conflict_reward_not_allowed","category":"StateConsistency","path":"game_state/meta/afterlife_spiritual_conflict_state.json.recentConflicts[0].rewardAudit","message":"Этот terminal afterlife conflict outcome не может выдавать currency reward.","expected":"resolved contested player victory with diceAudit.outcomeBand=player_success|decisive_player_success","actual":"terminalOutcome=negotiated_training"}],"repairPacketRefs":["afterlife_spiritual_conflict_reward_repair"]},"repair":{"attempts":1,"status":"accepted"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":true,"playerFacingOutputPresent":true,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-07-02T11:12:00Z"}
                """.Trim() + Environment.NewLine,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "current-session",
                  "requestId": "current-repair",
                  "turnNumber": 10,
                  "currentRealm": "Chaos Sea",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "afterlife_conflict_reward_not_allowed",
                      "category": "StateConsistency",
                      "path": "game_state/meta/afterlife_spiritual_conflict_state.json.recentConflicts[0].rewardAudit",
                      "message": "Этот terminal afterlife conflict outcome не может выдавать currency reward.",
                      "expected": "resolved contested player victory with diceAudit.outcomeBand=player_success|decisive_player_success",
                      "actual": "terminalOutcome=negotiated_training"
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "afterlife_conflict_reward_not_allowed", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var markdown = File.ReadAllText(lessonsMarkdownPath, Encoding.UTF8);
            Assert.Contains("afterlife_spiritual_conflict_reward_repair", markdown, StringComparison.Ordinal);
            Assert.Contains("rewardAudit", markdown, StringComparison.Ordinal);
            Assert.Contains("player_success", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("negotiated", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("remove", markdown, StringComparison.OrdinalIgnoreCase);

            var lessonsJsonPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.json");
            using var document = JsonDocument.Parse(File.ReadAllText(lessonsJsonPath, Encoding.UTF8));
            var lesson = document.RootElement.GetProperty("lessons")[0];
            Assert.Equal("VALIDATION_REPAIR_TEMPLATE.md", lesson.GetProperty("preferredHarnessSurface").GetString());
            Assert.Contains("afterlife_spiritual_conflict_reward_repair", lesson.GetProperty("acceptedFix").GetString(), StringComparison.Ordinal);
            Assert.Contains("remove rewardAudit", lesson.GetProperty("acceptedFix").GetString(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_AfterlifeEntityProfileScaffoldLessonsNameProfileRepair()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-afterlife-profile-scaffold-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(control, "gm_trajectory_ledger.jsonl"),
                """
                {"recordId":"gmtraj_afterlife_profile_scaffold","kind":"repair","sessionId":"prior","turnId":"repair-afterlife-profile","requestId":"repair-afterlife-profile","turnNumber":9,"realm":"ChaosSea","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"clipboard"},"validation":{"status":"accepted","issueKinds":["afterlife_entity_profile_agency_goals_not_object","afterlife_entity_profile_missing_progression_strategy","afterlife_entity_profile_missing_ledger","incomplete_special_art_learning_receipt"],"diagnostics":[{"code":"afterlife_entity_profile_agency_goals_not_object","category":"StateConsistency","path":"game_state/meta/afterlife_entity_profiles.json.profiles[0].goals","message":"goals профиля духовной сущности должен быть object.","expected":"object","actual":"Array"}],"repairPacketRefs":["afterlife_entity_profile_scaffold_repair"]},"repair":{"attempts":1,"status":"accepted"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":true,"playerFacingOutputPresent":true,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-07-02T11:22:00Z"}
                """.Trim() + Environment.NewLine,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "current-session",
                  "requestId": "current-repair",
                  "turnNumber": 10,
                  "currentRealm": "Chaos Sea",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "afterlife_entity_profile_missing_progression_strategy",
                      "category": "StateConsistency",
                      "path": "game_state/meta/afterlife_entity_profiles.json.profiles[0].progressionStrategy",
                      "message": "Профиль должен явно хранить progressionStrategy.",
                      "expected": "object",
                      "actual": "missing"
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "afterlife_entity_profile_scaffold_repair", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var markdown = File.ReadAllText(lessonsMarkdownPath, Encoding.UTF8);
            Assert.Contains("goals", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("progressionStrategy", markdown, StringComparison.Ordinal);
            Assert.Contains("ledger", markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("specialArtLearningReceipts", markdown, StringComparison.Ordinal);
            Assert.Contains("initialTier", markdown, StringComparison.Ordinal);

            var lessonsJsonPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.json");
            using var document = JsonDocument.Parse(File.ReadAllText(lessonsJsonPath, Encoding.UTF8));
            var lesson = document.RootElement.GetProperty("lessons")[0];
            Assert.Equal("VALIDATION_REPAIR_TEMPLATE.md", lesson.GetProperty("preferredHarnessSurface").GetString());
            Assert.Contains("minimum profile scaffold", lesson.GetProperty("acceptedFix").GetString(), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("specialArtLearningReceipts", lesson.GetProperty("acceptedFix").GetString(), StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_RendersMortalLocationTransitionTemplate()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-mortal-location-template-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");

        Process? process = null;
        try
        {
            Directory.CreateDirectory(session);
            WriteDaemonConfig(session);
            process = StartDaemon(session, logPath);

            var templatePath = Path.Combine(
                session,
                "game_state",
                "control",
                "gm_context_pack",
                "Templates",
                "MORTAL_LOCATION_TRANSITION_TEMPLATE.md");
            Assert.True(WaitForFileContaining(templatePath, "Mortal Location Materialization v1", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var template = File.ReadAllText(templatePath, Encoding.UTF8);
            Assert.Contains("current_scene_creation", template, StringComparison.Ordinal);
            Assert.Contains("world_map_creation", template, StringComparison.Ordinal);
            Assert.Contains("world_map_link_creation", template, StringComparison.Ordinal);
            Assert.Contains("exact permanent locationId", template, StringComparison.Ordinal);
            Assert.Contains("exact permanent linkId", template, StringComparison.Ordinal);
            Assert.Contains("knownExits and adjacencyMap are client-derived", template, StringComparison.Ordinal);
            Assert.Contains("narrative color", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("storageUpdates", template, StringComparison.Ordinal);
            Assert.Contains("threatsToAdd", template, StringComparison.Ordinal);
            Assert.Contains("full-turn resubmission", template, StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_RendersMortalNpcUpdateTemplate()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-mortal-npc-template-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");

        Process? process = null;
        try
        {
            Directory.CreateDirectory(session);
            WriteDaemonConfig(session);
            process = StartDaemon(session, logPath, OperatingSystem.IsWindows() ? "powershell.exe" : "pwsh");

            var templatePath = Path.Combine(
                session,
                "game_state",
                "control",
                "gm_context_pack",
                "Templates",
                "MORTAL_NPC_UPDATE_TEMPLATE.md");
            Assert.True(WaitForFileContaining(templatePath, "Minimal safe NPC scene object", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var template = File.ReadAllText(templatePath, Encoding.UTF8);
            // Parse the actual exported creation example, not another occurrence in the pack.
            var normalizedTemplate = template.Replace("\r\n", "\n");
            var creationHeading = normalizedTemplate.IndexOf("## Minimal safe NPC scene object", StringComparison.Ordinal);
            Assert.True(creationHeading >= 0);
            var creationStart = normalizedTemplate.IndexOf("```json\n", creationHeading, StringComparison.Ordinal);
            Assert.True(creationStart >= 0);
            creationStart += "```json\n".Length;
            var creationEnd = normalizedTemplate.IndexOf("\n```", creationStart, StringComparison.Ordinal);
            Assert.True(creationEnd > creationStart);
            using var creation = JsonDocument.Parse(normalizedTemplate[creationStart..creationEnd]);
            Assert.True(creation.RootElement.TryGetProperty("resourceMaterialization", out var resourceEnvelope),
                "Exported compact new-NPC object omits mandatory resourceMaterialization.");
            Assert.Equal("resources", Assert.Single(resourceEnvelope.EnumerateObject()).Name);
            var resourceEntries = resourceEnvelope.GetProperty("resources").EnumerateArray().ToArray();
            Assert.NotEmpty(resourceEntries);
            Assert.Contains(resourceEntries, entry => entry.GetProperty("resourceKey").GetString() == "health");
            foreach (var entry in resourceEntries)
            {
                Assert.Equal(new[] { "maximum", "resourceKey" },
                    entry.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
                Assert.True(entry.GetProperty("maximum").TryGetDouble(out var maximum) && double.IsFinite(maximum) && maximum > 0);
            }
            Assert.Contains("Existing NPCs must not resend resourceMaterialization", template, StringComparison.Ordinal);
            Assert.Contains("Do not author current values or resource receipts", template, StringComparison.Ordinal);
            Assert.Contains("NPCsInScene", template, StringComparison.Ordinal);
            Assert.Contains("progressionProfile", template, StringComparison.Ordinal);
            Assert.Contains("experienceDelta", template, StringComparison.Ordinal);
            Assert.Contains("advance at `>=`", template, StringComparison.Ordinal);
            Assert.Contains("baseline profile is not installed or replaced", template, StringComparison.Ordinal);
            Assert.Contains("capOverflow: discard", template, StringComparison.Ordinal);
            foreach (var required in new[]
                     {
                         "progression.skillAwards", "floor(levelsGained / 2)", "not even-level crossings",
                         "newSkill", "masteryIncrease", "NPCPassiveSkillMasteryChanges",
                         "lore/current_world/world_setting.json", "fixedIncrements", "perLevel",
                         "allocatedPoints", "pointsPerLevel", "allowedKeys",
                         "malformed present policy blocks", "separate from #1533 private",
                         "E_CLI_Mortal_Npc_Progression_Consequences.txt",
                         "progressionProfileChange", "install", "replace", "true absence",
                         "preserve level and stored XP", "no simultaneous XP",
                         "no implicit advancement or discard", "E_CLI_Mortal_Npc_Profile_Change.txt"
                     })
                Assert.Contains(required, template, StringComparison.Ordinal);
            var contextPack = Path.GetDirectoryName(Path.GetDirectoryName(templatePath)!)!;
            var repair = File.ReadAllText(Path.Combine(contextPack, "Templates", "VALIDATION_REPAIR_TEMPLATE.md"), Encoding.UTF8);
            foreach (var required in new[]
                     {
                         "npc_progression_skill_award_unfulfilled", "npc_progression_characteristic_delta",
                         "Never delete a required award", "rewrite authenticated originals",
                         "does not replace #1533", "Preserve authored private report rows",
                         "progressionProfileChange", "npc_profile_change_assets_changed",
                         "no implicit advancement or discard", "Never convert a failed XP command"
                     })
                Assert.Contains(required, repair, StringComparison.Ordinal);
            foreach (var example in new[] { "E_CLI_Mortal_Npc_Progression.txt", "E_CLI_Mortal_Npc_Progression_Consequences.txt", "E_CLI_Mortal_Npc_Profile_Change.txt" })
                Assert.Equal(File.ReadAllText(Path.Combine(LocateRepoRoot(), "Examples", example), Encoding.UTF8),
                    File.ReadAllText(Path.Combine(contextPack, "Examples", example), Encoding.UTF8));
            Assert.Contains("known current location", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("same-turn new location", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("\"currentLocationId\": \"<currentLocationData.locationId for known current location>\"", template, StringComparison.Ordinal);
            Assert.Contains("currentLocationId` to `null", template, StringComparison.Ordinal);
            Assert.Contains("\"attitude\": \"Neutral\"", template, StringComparison.Ordinal);
            Assert.Contains("Conformist", template, StringComparison.Ordinal);
            Assert.Contains("Pragmatist", template, StringComparison.Ordinal);
            Assert.Contains("Dissident", template, StringComparison.Ordinal);
            Assert.Contains("relationshipLock", template, StringComparison.Ordinal);
            Assert.Contains("Actors outside scope", template, StringComparison.Ordinal);
            Assert.Contains("Role-identifiable visible, speaking, acting, clue-giving, or directly addressed scene actors are NPC candidates even when their personal name is unknown", template, StringComparison.Ordinal);
            Assert.Contains("Use a stable role-based visible name", template, StringComparison.Ordinal);
            Assert.Contains("current-world canonical characteristic authority", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("\"setting_defined_characteristic_key\": 0", template, StringComparison.Ordinal);
            foreach (var universalKey in new[]
                     {
                         "strength", "dexterity", "constitution", "intelligence", "wisdom", "faith",
                         "attractiveness", "trade", "persuasion", "perception", "luck", "speed"
                     })
            {
                Assert.DoesNotContain($"\"{universalKey}\":", template, StringComparison.OrdinalIgnoreCase);
            }

            var readmePath = Path.Combine(session, "game_state", "control", "gm_context_pack", "README.md");
            Assert.True(WaitForFileContaining(readmePath, "Mortal World NPC updates", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));
            var readme = File.ReadAllText(readmePath, Encoding.UTF8);
            Assert.Contains("Mortal World NPC updates", readme, StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_RendersMortalFactionUpdateTemplate()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-mortal-faction-template-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");

        Process? process = null;
        try
        {
            Directory.CreateDirectory(session);
            WriteDaemonConfig(session);
            process = StartDaemon(session, logPath);

            var templatePath = Path.Combine(
                session,
                "game_state",
                "control",
                "gm_context_pack",
                "Templates",
                "MORTAL_FACTION_UPDATE_TEMPLATE.md");
            Assert.True(WaitForFileContaining(templatePath, "Mortal faction identity repair", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var template = File.ReadAllText(templatePath, Encoding.UTF8);
            Assert.Contains("game_state/factions/faction_core.json", template, StringComparison.Ordinal);
            Assert.Contains("factions[]", template, StringComparison.Ordinal);
            Assert.Contains("factionId", template, StringComparison.Ordinal);
            Assert.Contains("sidecar", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("create the missing faction", template, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_RendersMortalExperienceLevelTemplate()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-mortal-experience-template-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");

        Process? process = null;
        try
        {
            Directory.CreateDirectory(session);
            WriteDaemonConfig(session);
            process = StartDaemon(session, logPath);

            var templatePath = Path.Combine(
                session,
                "game_state",
                "control",
                "gm_context_pack",
                "Templates",
                "MORTAL_EXPERIENCE_LEVEL_TEMPLATE.md");
            Assert.True(WaitForFileContaining(templatePath, "Mortal experience and level template", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var template = File.ReadAllText(templatePath, Encoding.UTF8);
            Assert.Contains("game_state/player/experience.json", template, StringComparison.Ordinal);
            Assert.Contains("experienceGained", template, StringComparison.Ordinal);
            Assert.Contains("currentExperience", template, StringComparison.Ordinal);
            Assert.Contains("experienceForNextLevel", template, StringComparison.Ordinal);
            Assert.Contains("playerLevel", template, StringComparison.Ordinal);
            Assert.Contains("stat points", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("level-up", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("empty structural file", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("first complete progression tuple", template, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(
                "Fresh Mortal bootstrap creates the baseline file with `playerLevel`",
                template,
                StringComparison.Ordinal);

            var readmePath = Path.Combine(session, "game_state", "control", "gm_context_pack", "README.md");
            Assert.True(WaitForFileContaining(readmePath, "Mortal World experience and level progression", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));
            var readme = File.ReadAllText(readmePath, Encoding.UTF8);
            Assert.Contains("Mortal World experience and level progression", readme, StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonContextPack_RendersMortalCombatStateTemplate()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-mortal-combat-template-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");

        Process? process = null;
        try
        {
            Directory.CreateDirectory(session);
            WriteDaemonConfig(session);
            process = StartDaemon(session, logPath);

            var templatePath = Path.Combine(
                session,
                "game_state",
                "control",
                "gm_context_pack",
                "Templates",
                "MORTAL_COMBAT_STATE_TEMPLATE.md");
            Assert.True(WaitForFileContaining(templatePath, "Mortal combat state template", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var template = File.ReadAllText(templatePath, Encoding.UTF8);
            Assert.Contains("game_state/combat/enemies.json", template, StringComparison.Ordinal);
            Assert.Contains("game_state/combat/allies.json", template, StringComparison.Ordinal);
            Assert.Contains("game_state/combat/combat_log.json", template, StringComparison.Ordinal);
            Assert.Contains("/бой", template, StringComparison.Ordinal);
            Assert.Contains("skillMasteryChanges", template, StringComparison.Ordinal);
            Assert.Contains("experience.json", template, StringComparison.Ordinal);

            var readmePath = Path.Combine(session, "game_state", "control", "gm_context_pack", "README.md");
            Assert.True(WaitForFileContaining(readmePath, "Mortal World combat state", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));
            var readme = File.ReadAllText(readmePath, Encoding.UTF8);
            Assert.Contains("Mortal World combat state", readme, StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public async Task DaemonContextPack_RendersMortalSkillProgressionTemplate()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-mortal-skill-template-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");

        Process? process = null;
        Task<string>? stdout = null;
        Task<string>? stderr = null;
        BookOfEternityClient.Core.FileSystemManager? files = null;
        Exception? testFailure = null;
        try
        {
            Directory.CreateDirectory(session);
            WriteDaemonConfig(session);
            files = await GmHelperContractScenario.PrepareSessionAsync(session);
            process = StartDaemon(session, logPath, OperatingSystem.IsWindows() ? "powershell.exe" : "pwsh");
            stdout = process.StandardOutput.ReadToEndAsync();
            stderr = process.StandardError.ReadToEndAsync();

            var contextPack = Path.Combine(session, "game_state", "control", "gm_context_pack");
            var templatePath = Path.Combine(contextPack, "Templates", "MORTAL_SKILL_PROGRESSION_TEMPLATE.md");
            var manifestPath = Path.Combine(contextPack, "context_pack_manifest.json");
            Assert.True(
                WaitForFileContaining(manifestPath, "compact_mortal_skill_progression_template", process, TimeSpan.FromSeconds(20)),
                process.HasExited ? (await stdout) + (await stderr) : "The real daemon did not finish rendering its context pack within 20 seconds.");

            using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
            var livingWorldTemplate = Assert.Single(manifest.RootElement.GetProperty("templates").EnumerateArray(),
                item => item.GetProperty("role").GetString() == "compact_mortal_living_world_template");
            Assert.Equal("Templates/MORTAL_LIVING_WORLD_TEMPLATE.md", livingWorldTemplate.GetProperty("relativePath").GetString());
            var livingWorldText = File.ReadAllText(Path.Combine(contextPack, "Templates", "MORTAL_LIVING_WORLD_TEMPLATE.md"), Encoding.UTF8);
            foreach (var token in new[] { "mortal_living_world_report.json", "noSignificantChange", "newly due",
                         "mortal_living_world_history.json", "client-owned", "FilesModified", "not full feature acceptance",
                         "For ordinary assessed Mortal turns", "Diagnosis supports noSignificantChange only",
                         "do not recreate a consumed report", "Existing cycle backlog alone does not forbid",
                         "Local QTE cannot consume a living-world report",
                         "Simulate NPC goals, location threats and faction projects",
                         "A chronicle entry alone cannot move", "quiet interval can stay quiet",
                         "NPCInventoryAdds", "operation \"acquire\"", "<exact creationRef>" })
                Assert.Contains(token, livingWorldText, StringComparison.Ordinal);
            Assert.Contains("relay_worker.py gm-page", livingWorldText, StringComparison.Ordinal);
            Assert.Contains("original.history", livingWorldText, StringComparison.Ordinal);
            Assert.Contains("new catalogue/cursor", livingWorldText, StringComparison.Ordinal);
            Assert.Contains("fragment.text", livingWorldText, StringComparison.Ordinal);
            Assert.Contains("all fragments", livingWorldText, StringComparison.Ordinal);
            var livingWorldExample = Assert.Single(manifest.RootElement.GetProperty("docs").EnumerateArray(),
                item => item.GetProperty("role").GetString() == "mortal_living_world_examples");
            Assert.Equal("Examples/E_CLI_Mortal_Living_World.txt", livingWorldExample.GetProperty("relativePath").GetString());
            Assert.Equal(File.ReadAllText(Path.Combine(TestRepoPaths.RepoRoot, "Examples/E_CLI_Mortal_Living_World.txt")),
                File.ReadAllText(livingWorldExample.GetProperty("sessionPath").GetString()!));
            var cargoDoc = Assert.Single(manifest.RootElement.GetProperty("docs").EnumerateArray(),
                item => item.GetProperty("role").GetString() == "mortal_vehicle_birth_cargo_example");
            Assert.Equal("Examples/E_CLI_New_Vehicle_Cargo_Materialization.txt", cargoDoc.GetProperty("relativePath").GetString());
            Assert.Equal(File.ReadAllText(Path.Combine(TestRepoPaths.RepoRoot, "Examples/E_CLI_New_Vehicle_Cargo_Materialization.txt")),
                File.ReadAllText(cargoDoc.GetProperty("sessionPath").GetString()!));
            var itemTemplate = File.ReadAllText(Path.Combine(contextPack, "Templates", "MORTAL_ITEM_MATERIALIZATION_TEMPLATE.md"));
            Assert.Contains("new_vehicle_inventory", itemTemplate, StringComparison.Ordinal);
            Assert.Contains("UpdateVehicles[i].vehicleRef", itemTemplate, StringComparison.Ordinal);
            Assert.Contains("measuredConfiguration", itemTemplate, StringComparison.Ordinal);
            Assert.Contains("Do not strip nested custom fields", itemTemplate, StringComparison.Ordinal);
            var storageTemplate = File.ReadAllText(Path.Combine(contextPack, "Templates", "MORTAL_LOCATION_TRANSITION_TEMPLATE.md"));
            Assert.Contains("every authorizedUsers.playerId must be exactly player_current", storageTemplate, StringComparison.Ordinal);
            Assert.Contains("hasFullAccess=false remains restricted even for the owner", storageTemplate, StringComparison.Ordinal);
            Assert.Contains("Never author or repair schemaVersion/entries", storageTemplate, StringComparison.Ordinal);
            Assert.Contains("Do not infer faction access from membership", storageTemplate, StringComparison.Ordinal);
            Assert.Contains("\"storageId\":\"storage_locked\"", storageTemplate, StringComparison.Ordinal);
            Assert.Contains("mortal_existing_storage_birth_v1", storageTemplate, StringComparison.Ordinal);
            Assert.Contains("mortal_current_storage_cargo_birth_v1", storageTemplate, StringComparison.Ordinal);
            Assert.Contains("mortal_offscreen_storage_cargo_birth_v1", storageTemplate, StringComparison.Ordinal);
            Assert.Contains("contents: []", storageTemplate, StringComparison.Ordinal);
            Assert.Contains("same-turn new-location targets are not supported", storageTemplate, StringComparison.Ordinal);
            Assert.Contains("\"hasFullAccess\":false,\"contents\":[]", storageTemplate, StringComparison.Ordinal);


            var skillTemplate = Assert.Single(manifest.RootElement.GetProperty("templates").EnumerateArray(),
                item => item.GetProperty("role").GetString() == "compact_mortal_skill_progression_template");
            Assert.Equal("Templates/MORTAL_SKILL_PROGRESSION_TEMPLATE.md", skillTemplate.GetProperty("relativePath").GetString());
            Assert.Equal(templatePath, skillTemplate.GetProperty("sessionPath").GetString());
            Assert.True(skillTemplate.GetProperty("generated").GetBoolean());

            var template = File.ReadAllText(templatePath, Encoding.UTF8);
            Assert.Contains("passiveSkillChanges", template, StringComparison.Ordinal);
            Assert.Contains("activeSkillChanges", template, StringComparison.Ordinal);
            Assert.Contains("skillMasteryChanges", template, StringComparison.Ordinal);
            Assert.Contains("attribute-only check", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("prose-only learning", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("explicit GM-authored active and passive skills", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("structuredGmAuthority.playerSkills", template, StringComparison.Ordinal);
            Assert.Contains("fresh Mortal bootstrap", template, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Чтение свидетельских меток", template, StringComparison.Ordinal);
            Assert.DoesNotContain("Р§С‚РµРЅРёРµ", template, StringComparison.Ordinal);
            Assert.Contains("character-for-character, including case and Unicode", template, StringComparison.Ordinal);
            Assert.Contains("A case-variant or Unicode-confusable spelling never satisfies a reference or mastery initialization", template, StringComparison.Ordinal);
            Assert.Contains("distinct exact canonical names remain distinct", template, StringComparison.Ordinal);
            Assert.Contains("mortal_skill_reference_identity_repair", template, StringComparison.Ordinal);
            Assert.Contains("read every `exactFieldCorrections` entry and its `repairHint`", template, StringComparison.Ordinal);
            Assert.Contains("indexed `skillName` for the same actor", template, StringComparison.Ordinal);
            Assert.Contains("preserving mastery levels, progress and every unrelated field", template, StringComparison.Ordinal);
            Assert.Contains("Do not delete mastery entries, invent skills, rename canonical skills, move mastery between actors", template, StringComparison.Ordinal);
            Assert.Contains("If an existing entry belongs to another real skill, preserve it", template, StringComparison.Ordinal);
            Assert.Contains("stop and request clarification", template, StringComparison.Ordinal);
            Assert.Contains("descriptive `expected` text is not a literal `skillName`", template, StringComparison.Ordinal);
            Assert.Contains("no target may be guessed", template, StringComparison.Ordinal);
            Assert.Contains("A spelling repair does not require a training purchase", template, StringComparison.Ordinal);
            Assert.Contains("Call `Complete-BoeValidationRepair` only after all corrections are resolved, using the current request's exact metadata", template, StringComparison.Ordinal);

            // These are real daemon-rendered artifacts, not source-text stand-ins.
            // Both first output and output-only repair must retain the private report.
            foreach (var outputTemplateName in new[] { "TURN_OUTPUT_TEMPLATE.md", "OUTPUT_ARTIFACT_REPAIR_TEMPLATE.md" })
            {
                var outputTemplate = File.ReadAllText(Path.Combine(contextPack, "Templates", outputTemplateName), Encoding.UTF8);
                Assert.Contains("npcSkillClaims", outputTemplate, StringComparison.Ordinal);
                Assert.Contains("Mortal no-claim skeleton", outputTemplate, StringComparison.Ordinal);
                Assert.Contains("never replace a missing or authored report with synthetic []", outputTemplate, StringComparison.Ordinal);
                Assert.Contains("actorKey", outputTemplate, StringComparison.Ordinal);
                Assert.Contains("narrativeQuote", outputTemplate, StringComparison.Ordinal);
                Assert.Contains("not proof of prose completeness", outputTemplate, StringComparison.Ordinal);
                Assert.Contains("Afterlife is unchanged", outputTemplate, StringComparison.Ordinal);
            }

            var readme = File.ReadAllText(Path.Combine(contextPack, "README.md"), Encoding.UTF8);
            Assert.Contains("Mortal World skill progression", readme, StringComparison.Ordinal);
        }
        catch (Exception failure)
        {
            testFailure = failure;
            throw;
        }
        finally
        {
            var cleanupFailures = new List<Exception>();
            try
            {
                if (process is not null)
                {
                    try
                    {
                        if (!process.HasExited)
                            process.Kill(entireProcessTree: true);
                        using var exitDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                        await process.WaitForExitAsync(exitDeadline.Token);
                        if (stdout is not null && stderr is not null)
                            await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(5));
                        Assert.True(process.HasExited);
                    }
                    catch (Exception failure)
                    {
                        cleanupFailures.Add(failure);
                    }
                    finally
                    {
                        try { process.Dispose(); }
                        catch (Exception failure) { cleanupFailures.Add(failure); }
                    }
                }
            }
            finally
            {
                try
                {
                    if (files is not null)
                    {
                        using var leaseDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                        await using var lease = await files.AcquireCanonicalWriteLeaseAsync(cancellationToken: leaseDeadline.Token);
                        Assert.NotNull(files.ReadExistingSessionGeneration(lease));
                    }
                }
                catch (Exception failure)
                {
                    cleanupFailures.Add(failure);
                }
                finally
                {
                    try
                    {
                        if (Directory.Exists(root))
                            Directory.Delete(root, recursive: true);
                        Assert.False(Directory.Exists(root));
                    }
                    catch (Exception failure)
                    {
                        cleanupFailures.Add(failure);
                    }
                }
            }
            if (cleanupFailures.Count != 0)
            {
                if (testFailure is not null)
                    cleanupFailures.Insert(0, testFailure);
                throw new AggregateException("Mortal skill template test cleanup failed.", cleanupFailures);
            }
        }
    }

    [Fact]
    public void DaemonContextPack_RoutesNpcLocationExperienceLessonToMortalNpcTemplate()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-gm-npc-location-lessons-" + Guid.NewGuid().ToString("N"));
        var session = Path.Combine(root, "game_session");
        var logPath = Path.Combine(root, "daemon.log");
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        Process? process = null;
        try
        {
            WriteDaemonConfig(session);
            File.WriteAllText(
                Path.Combine(control, "gm_trajectory_ledger.jsonl"),
                """
                {"recordId":"gmtraj_npc_location_fix","kind":"repair","sessionId":"prior","turnId":"repair-npc-location","requestId":"repair-npc-location","turnNumber":4,"realm":"MortalWorld","mode":"validation_repair","contextPackPath":"game_state/control/gm_context_pack","templateVersions":{"turnOutput":"v1","validationRepair":"v1","actorReasoning":"v1"},"dispatch":{"attempts":1,"busyRetries":0,"timeout":false,"status":"clipboard"},"validation":{"status":"accepted","issueKinds":["npc_same_turn_initial_location_requires_null_current_location","missing_actor_current_location"],"repairPacketRefs":[]},"repair":{"attempts":1,"status":"accepted"},"workerEvents":[],"rollbackEvents":[],"rubric":{"validTurn":true,"playerFacingOutputPresent":true,"implementationSourceRead":false,"rawWrongRealmWrite":false,"manualReasoningNeeded":false,"missingHarnessTool":null},"createdAt":"2026-06-26T10:01:00Z"}
                """.Trim() + Environment.NewLine,
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(control, "validation_repair_request.json"),
                """
                {
                  "sessionId": "current-session",
                  "requestId": "current-repair",
                  "turnNumber": 5,
                  "currentRealm": "Mortal World",
                  "revalidationAttempt": 1,
                  "errors": [
                    {
                      "code": "npc_same_turn_initial_location_requires_null_current_location",
                      "category": "StateConsistency",
                      "section": "NPC",
                      "message": "Same-turn NPC location shape is invalid."
                    }
                  ]
                }
                """,
                Encoding.UTF8);

            process = StartDaemon(session, logPath);
            var lessonsMarkdownPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.md");
            Assert.True(WaitForFileContaining(lessonsMarkdownPath, "MORTAL_NPC_UPDATE_TEMPLATE.md", process, TimeSpan.FromSeconds(20)), ReadProcessOutput(process));

            var lessonsJsonPath = Path.Combine(control, "gm_context_pack", "Lessons", "GM_EXPERIENCE_LESSONS.json");
            using var document = JsonDocument.Parse(File.ReadAllText(lessonsJsonPath, Encoding.UTF8));
            var lesson = document.RootElement.GetProperty("lessons")[0];
            Assert.Equal("MORTAL_NPC_UPDATE_TEMPLATE.md", lesson.GetProperty("preferredHarnessSurface").GetString());
            Assert.Contains("currentLocationId to JSON null", lesson.GetProperty("acceptedFix").GetString(), StringComparison.Ordinal);
            Assert.Contains("initialLocationId", lesson.GetProperty("acceptedFix").GetString(), StringComparison.Ordinal);
        }
        finally
        {
            StopProcess(process);
            try { Directory.Delete(root, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void DaemonTurnAndRepairPrompts_PreferCompactTemplatesOverLargeExamples()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var turnBlock = ExtractFunctionBlock(daemon, "function Process-TurnCore {");
        var repairBlock = ExtractFunctionBlock(daemon, "function Process-RepairRequestCore {");
        var terminalFailureBlock = ExtractFunctionBlock(daemon, "function Process-TerminalProtocolFailureRequestCore {");

        Assert.Contains("$($script:GmCompactTemplateDirective)", turnBlock, StringComparison.Ordinal);
        Assert.Contains("$($script:GmCompactTemplateDirective)", repairBlock, StringComparison.Ordinal);
        Assert.Contains("$($script:GmCompactTemplateDirective)", terminalFailureBlock, StringComparison.Ordinal);

        Assert.Contains("'$($script:CompactTurnOutputTemplatePath)'", turnBlock, StringComparison.Ordinal);
        Assert.Contains("'$($script:CompactProgressionReportTemplatePath)'", turnBlock, StringComparison.Ordinal);
        Assert.Contains("'$($script:CompactActorReasoningTemplatePath)'", turnBlock, StringComparison.Ordinal);
        Assert.Contains("'$($script:CompactMortalNpcTemplatePath)'", turnBlock, StringComparison.Ordinal);
        Assert.Contains("'$($script:CompactMortalCombatTemplatePath)'", turnBlock, StringComparison.Ordinal);
        Assert.Contains("'$($script:CompactTempoAdvantageTemplatePath)'", turnBlock, StringComparison.Ordinal);
        Assert.Contains("before opening large copied examples", turnBlock, StringComparison.Ordinal);

        Assert.Contains("'$($script:CompactValidationRepairTemplatePath)'", repairBlock, StringComparison.Ordinal);
        Assert.Contains("'$($script:CompactActorReasoningTemplatePath)'", repairBlock, StringComparison.Ordinal);
        Assert.Contains("'$($script:CompactMortalNpcTemplatePath)'", repairBlock, StringComparison.Ordinal);
        Assert.Contains("'$($script:CompactMortalCombatTemplatePath)'", repairBlock, StringComparison.Ordinal);
        Assert.Contains("harnessRepairPackets", repairBlock, StringComparison.Ordinal);
        Assert.Contains("before opening large copied examples", repairBlock, StringComparison.Ordinal);

        Assert.Contains("'$($script:CompactValidationRepairTemplatePath)'", terminalFailureBlock, StringComparison.Ordinal);
        Assert.Contains("terminal_protocol_failure_request.json", terminalFailureBlock, StringComparison.Ordinal);
        Assert.Contains("before opening large copied examples", terminalFailureBlock, StringComparison.Ordinal);

        Assert.DoesNotContain("You MUST read '$($script:TaskGuideMainPath)' and '$($script:ExampleMainPath)' before writing files.", turnBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("You MUST reread $GameSessionPath\\game_state\\control\\validation_repair_request.json plus '$($script:TaskGuideMainPath)' and '$($script:ExampleMainPath)'.", repairBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("You MUST reread $GameSessionPath\\game_state\\control\\terminal_protocol_failure_request.json plus '$($script:TaskGuideMainPath)' and '$($script:ExampleMainPath)'.", terminalFailureBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonRepairPrompt_ExplainsMortalSkillProgressionShapePacket()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("mortal_skill_progression_shape_repair", daemon, StringComparison.Ordinal);
        Assert.Contains("activeSkillChanges", daemon, StringComparison.Ordinal);
        Assert.Contains("passiveSkillChanges", daemon, StringComparison.Ordinal);
        Assert.Contains("skillMasteryChanges", daemon, StringComparison.Ordinal);
        Assert.Contains("pending_training_showcase_requests.json", daemon, StringComparison.Ordinal);
        Assert.Contains("do not charge", daemon, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DaemonContextPack_CopiesTrainingShowcaseExample()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var contextPackBlock = ExtractFunctionBlock(daemon, "function Write-GmContextPack {");

        Assert.Contains(@"Examples\E_CLI_Training_Showcases.txt", contextPackBlock, StringComparison.Ordinal);
        Assert.Contains("training_showcase_example", contextPackBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonTerminalObservation_DoesNotDeleteClientOwnedTurnRequest()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("$script:ObservedTerminalRequestKeys", daemon, StringComparison.Ordinal);
        Assert.Contains("$ObservedTerminalRequestKeysFile", daemon, StringComparison.Ordinal);
        Assert.Contains("gm_observed_terminal_requests.json", daemon, StringComparison.Ordinal);
        Assert.Contains("function Load-ObservedTerminalRequestKeys", daemon, StringComparison.Ordinal);
        Assert.Contains("function Save-ObservedTerminalRequestKeys", daemon, StringComparison.Ordinal);
        Assert.Contains("Add-ObservedTerminalRequestKey", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("Remove-Item $RequestPath", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("Remove-Item -Path $RequestPath", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("_fs.DeleteFile(\"input/turn_request.json\")", daemon, StringComparison.Ordinal);

        var addFunction = ExtractFunctionBlock(daemon, "function Add-ObservedTerminalRequestKey");
        Assert.Contains("Save-ObservedTerminalRequestKeys", addFunction, StringComparison.Ordinal);

        var loadIndex = daemon.IndexOf("Load-ObservedTerminalRequestKeys", StringComparison.Ordinal);
        var bannerIndex = daemon.IndexOf("# Banner", StringComparison.Ordinal);
        Assert.True(loadIndex >= 0 && bannerIndex > loadIndex, "Daemon must load persisted observed request keys before watcher startup.");
    }

    [Fact]
    public void DaemonTurnDispatch_RequiresMatchingPendingSnapshotContext()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("$PendingTurnSnapshotManifestFile", daemon, StringComparison.Ordinal);
        Assert.Contains("$PendingTurnSnapshotAuthorityFile", daemon, StringComparison.Ordinal);
        Assert.Contains("function Test-TurnRequestHasPendingSnapshotContext", daemon, StringComparison.Ordinal);
        Assert.Contains("Skipping stale turn request without matching pending snapshot context", daemon, StringComparison.Ordinal);

        var guardIndex = daemon.IndexOf("Test-TurnRequestHasPendingSnapshotContext -TurnRequest $turnRequest", StringComparison.Ordinal);
        var dispatchIndex = daemon.IndexOf("Dispatch-WithRetry -Message $message", StringComparison.Ordinal);
        Assert.True(
            guardIndex >= 0 && dispatchIndex >= 0 && guardIndex < dispatchIndex,
            "Daemon must reject stale turn_request.json before dispatching a prompt to GM.");

        var guardBlockStart = daemon.IndexOf("if (-not (Test-TurnRequestHasPendingSnapshotContext -TurnRequest $turnRequest))", StringComparison.Ordinal);
        Assert.True(guardBlockStart >= 0, "Expected a stale request guard in Process-Turn.");
        var guardBlockEnd = daemon.IndexOf("Write-Host \"\"", guardBlockStart, StringComparison.Ordinal);
        Assert.True(guardBlockEnd > guardBlockStart, "Expected the stale request guard before normal turn logging.");
        var guardBlock = daemon[guardBlockStart..guardBlockEnd];
        Assert.Contains("Add-ObservedTerminalRequestKey -Key $turnRequestKey", guardBlock, StringComparison.Ordinal);
        Assert.Contains("return", guardBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonTurnDispatch_ValidatesDetachedPendingSnapshotAuthorityBeforeDispatch()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("function Test-PendingTurnSnapshotAuthorityEnvelope", daemon, StringComparison.Ordinal);
        Assert.Contains("payloadJsonBase64", daemon, StringComparison.Ordinal);
        Assert.Contains("payloadSha256", daemon, StringComparison.Ordinal);
        Assert.Contains("SHA256", daemon, StringComparison.Ordinal);

        var contextGuard = ExtractFunctionBlock(daemon, "function Test-TurnRequestHasPendingSnapshotContext");
        Assert.Contains("Test-PendingTurnSnapshotAuthorityEnvelope", contextGuard, StringComparison.Ordinal);
        Assert.Contains("$manifest", contextGuard, StringComparison.Ordinal);
        Assert.Contains("$TurnRequest", contextGuard, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonRepairDispatch_RetriesWhenGmBridgeIsBusy()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        var functionBlock = ExtractFunctionBlock(daemon, "function Process-RepairRequestCore {");

        Assert.Contains("Dispatch-WithRetry -Message $message", functionBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("Send-ToCliWindow -Message $message | Out-Null", functionBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonRepairDispatch_ProvenBusyDefersWithoutTerminalStallReport()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var wrapper = ExtractFunctionBlock(daemon, "function Process-RepairRequest {");
        var core = ExtractFunctionBlock(daemon, "function Process-RepairRequestCore {");

        Assert.Contains("Process-RepairRequestCore -RepairPath $RepairPath", wrapper, StringComparison.Ordinal);
        Assert.Contains("$ownsConsumer -and $deferred -is [hashtable]", wrapper, StringComparison.Ordinal);
        Assert.Contains("$deferred.DeferredInputOperation.DeferredInputClosePending = $false", wrapper, StringComparison.Ordinal);
        Assert.Contains("$repairDispatchMaxWaitSeconds", core, StringComparison.Ordinal);
        Assert.Contains("Dispatch-WithRetry -Message $message -PendingPath $RepairPath -ExpectedSourceHash $pendingSnapshot.Hash -OperationKind repair -OperationRevision ([string]$attempt) -Operation $frozen -ReturnDetails -MaxWaitSeconds $repairDispatchMaxWaitSeconds", core, StringComparison.Ordinal);

        var dispatch = core.IndexOf("$dispatchDiagnostics = Dispatch-WithRetry", StringComparison.Ordinal);
        Assert.True(dispatch >= 0, "Expected validation repair dispatch call.");
        var deferral = core.IndexOf("$dispatchDiagnostics.Status -ceq 'bridge-dispatch-timeout' -and $dispatchDiagnostics.FrozenOperation", dispatch, StringComparison.Ordinal);
        var watch = core.IndexOf("New-GmValidationRepairArtifactWatchState", dispatch, StringComparison.Ordinal);
        Assert.True(deferral > dispatch && watch > deferral, "A proved zero-write refusal must defer before starting the artifact watch.");
        var deferredBlock = core[deferral..watch];
        Assert.Contains("DeferredInputClosePending = $true", deferredBlock, StringComparison.Ordinal);
        Assert.Contains("$script:LastRepairRequestDeferredInput = $dispatchDiagnostics.FrozenOperation", deferredBlock, StringComparison.Ordinal);
        Assert.Contains("return @{ DeferredInputOperation = $dispatchDiagnostics.FrozenOperation }", deferredBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("Write-DaemonJsonFileBestEffort -Path $ValidationRepairArtifactStallReportFile", deferredBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("gm_validation_repair_dispatch_unavailable", core, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonRepairDispatch_SkipsDiagnosticOnlyRepairRequests()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        var functionBlock = ExtractFunctionBlock(daemon, "function Process-RepairRequestCore {");

        Assert.Contains("metadataDiagnosticOnly", functionBlock, StringComparison.Ordinal);
        var guardIndex = functionBlock.IndexOf("$hasDiagnosticOnlyMetadata", StringComparison.Ordinal);
        var dispatchIndex = functionBlock.IndexOf("Dispatch-WithRetry -Message $message", StringComparison.Ordinal);
        Assert.True(guardIndex >= 0, "Expected Process-RepairRequest to inspect metadataDiagnosticOnly.");
        Assert.True(dispatchIndex > guardIndex, "Expected diagnostic-only guard before repair dispatch.");

        var guardBlock = functionBlock[guardIndex..dispatchIndex];
        Assert.Contains("Skipping diagnostic-only validation repair request", guardBlock, StringComparison.Ordinal);
        Assert.Contains("Write-GmTrajectoryRecord", guardBlock, StringComparison.Ordinal);
        Assert.Contains("-RepairStatus \"diagnostic-only-skipped\"", guardBlock, StringComparison.Ordinal);
        Assert.Contains("return", guardBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonTerminalProtocolDispatch_RetriesWhenGmBridgeIsBusy()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        var functionBlock = ExtractFunctionBlock(daemon, "function Process-TerminalProtocolFailureRequestCore {");

        Assert.Contains("Dispatch-WithRetry -Message $message", functionBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("Send-ToCliWindow -Message $message | Out-Null", functionBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonTurnWait_StopsWhenClientClosedPendingSnapshotContext()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains(
            "Turn wait closed because the client no longer has matching pending snapshot context",
            daemon,
            StringComparison.Ordinal);

        var waitLoopIndex = daemon.IndexOf("while ($null -eq $terminalSignal", StringComparison.Ordinal);
        var waitGuardIndex = daemon.IndexOf("Test-TurnRequestHasPendingSnapshotContext -TurnRequest $turnRequest", waitLoopIndex, StringComparison.Ordinal);
        var terminalPollIndex = daemon.IndexOf("Get-CorrelatedTerminalSignal -TurnRequest $turnRequest", waitLoopIndex, StringComparison.Ordinal);
        Assert.True(waitLoopIndex >= 0, "Expected a terminal wait loop.");
        Assert.True(waitGuardIndex > waitLoopIndex, "Expected pending snapshot guard inside the terminal wait loop.");
        Assert.True(terminalPollIndex > waitGuardIndex, "Expected stale pending snapshot guard before terminal polling in the wait loop.");

        var guardBlockEnd = daemon.IndexOf("$terminalSignal = Get-CorrelatedTerminalSignal", waitGuardIndex, StringComparison.Ordinal);
        Assert.True(guardBlockEnd > waitGuardIndex, "Expected the wait guard before terminal polling.");
        var guardBlock = daemon[waitGuardIndex..guardBlockEnd];
        Assert.Contains("Add-ObservedTerminalRequestKey -Key $turnRequestKey", guardBlock, StringComparison.Ordinal);
        Assert.Contains("break", guardBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonTurnWait_ClassifiesPendingSnapshotAuthorityTerminalErrorsAsHarnessFriction()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("function Get-MissingHarnessToolFromTerminalError", daemon, StringComparison.Ordinal);
        Assert.Contains("pending_turn_snapshot_authority_recovery_gap", daemon, StringComparison.Ordinal);
        Assert.Contains("Pending turn snapshot authority", daemon, StringComparison.Ordinal);

        var errorBranchIndex = daemon.IndexOf("elseif ($null -ne $terminalSignal -and $terminalSignal.Kind -eq \"error\")", StringComparison.Ordinal);
        var classifyIndex = daemon.IndexOf("Get-MissingHarnessToolFromTerminalError -TerminalSignal $terminalSignal", errorBranchIndex, StringComparison.Ordinal);
        var recordIndex = daemon.IndexOf("Write-GmTrajectoryRecord", errorBranchIndex, StringComparison.Ordinal);

        Assert.True(errorBranchIndex >= 0, "Expected terminal error branch.");
        Assert.True(classifyIndex > errorBranchIndex, "Expected terminal error branch to classify harness friction.");
        Assert.True(recordIndex > classifyIndex, "Expected harness friction classification before ledger write.");
    }

    [Fact]
    public void DaemonPendingSnapshotAuthority_AcceptsVersionedExactByteHashContracts()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var envelopeBlock = ExtractFunctionBlock(
            daemon,
            "function Test-PendingTurnSnapshotAuthorityEnvelope");
        var rollbackHashBlock = ExtractFunctionBlock(
            daemon,
            "function Test-PendingTurnSnapshotRollbackBackupHashes");
        var snapshotHashBlock = ExtractFunctionBlock(
            daemon,
            "function Test-PendingTurnSnapshotFileHashes");

        Assert.Contains("@(2, 3, 4) -notcontains $formatVersion", envelopeBlock, StringComparison.Ordinal);
        Assert.Contains("rollbackHashMode", envelopeBlock, StringComparison.Ordinal);
        Assert.Contains("snapshotHashMode", envelopeBlock, StringComparison.Ordinal);
        Assert.Contains("-HashBytesExactly ($formatVersion -ge 3)", envelopeBlock, StringComparison.Ordinal);
        Assert.Contains("-HashBytesExactly ($formatVersion -ge 4)", envelopeBlock, StringComparison.Ordinal);
        Assert.Contains("[System.IO.File]::ReadAllBytes", rollbackHashBlock, StringComparison.Ordinal);
        Assert.Contains("[System.IO.File]::ReadAllBytes", snapshotHashBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonTurnWait_EmitsTerminalErrorWhenBridgeReturnsIdleWithoutTerminalSignal()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("function Test-GmBridgeReturnedIdleWithoutTerminalSignal", daemon, StringComparison.Ordinal);
        Assert.Contains("gm_bridge_idle_without_terminal_signal", daemon, StringComparison.Ordinal);
        Assert.Contains("GM bridge returned to idle without a correlated terminal signal", daemon, StringComparison.Ordinal);
        Assert.Contains("Write tests for @filename", daemon, StringComparison.Ordinal);
        Assert.Contains(".IndexOf(\"› Implement {feature}\", [System.StringComparison]::Ordinal) -ge 0", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain(".Contains(\"› Implement {feature}\", [System.StringComparison]::Ordinal)", daemon, StringComparison.Ordinal);

        var waitLoopIndex = daemon.IndexOf("while ($null -eq $terminalSignal", StringComparison.Ordinal);
        var idleProbeIndex = daemon.IndexOf("Test-GmBridgeReturnedIdleWithoutTerminalSignal", waitLoopIndex, StringComparison.Ordinal);
        var timeoutIndex = daemon.IndexOf("Timeout after ${elapsed}s", waitLoopIndex, StringComparison.Ordinal);
        Assert.True(waitLoopIndex >= 0, "Expected a terminal wait loop.");
        Assert.True(idleProbeIndex > waitLoopIndex, "Expected idle-without-terminal detection inside the wait loop.");
        Assert.True(timeoutIndex > idleProbeIndex, "Expected idle-without-terminal detection before full timeout fallback.");
    }

    [Fact]
    public void DaemonTurnWait_DoesNotTreatCodexWorkingScreenAsIdle()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("function Test-GmBridgeDiagnosticsIndicatesActiveCodexWork", daemon, StringComparison.Ordinal);

        var functionBlock = ExtractFunctionBlock(daemon, "function Test-GmBridgeReturnedIdleWithoutTerminalSignal");
        var activeWorkGuardIndex = functionBlock.IndexOf("Test-GmBridgeDiagnosticsIndicatesActiveCodexWork -Text $visibleScreenText", StringComparison.Ordinal);
        var idlePromptIndex = functionBlock.IndexOf("$hasCodexIdlePrompt", StringComparison.Ordinal);
        var returnIndex = functionBlock.IndexOf("return ($ready -and $hasCodexIdlePrompt)", StringComparison.Ordinal);

        Assert.True(activeWorkGuardIndex >= 0, "Expected idle-terminal detection to inspect the visible Codex working state.");
        Assert.True(idlePromptIndex > activeWorkGuardIndex, "Expected active-work guard before idle-prompt classification.");
        Assert.True(returnIndex > activeWorkGuardIndex, "Expected active-work guard before the idle terminal shortcut can return true.");
    }

    [Fact]
    public void DaemonTurnWait_EmitsEarlyTerminalErrorWhenBridgeStallsWhilePreparingArtifacts()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("function Test-GmBridgeArtifactWritingStall", daemon, StringComparison.Ordinal);
        Assert.Contains("gm_bridge_artifact_write_stall", daemon, StringComparison.Ordinal);
        Assert.Contains("gm_artifact_write_stall_report.json", daemon, StringComparison.Ordinal);
        Assert.Contains("GM bridge appears stalled while preparing turn artifacts", daemon, StringComparison.Ordinal);
        Assert.Contains("Complete-BoeTurn", daemon, StringComparison.Ordinal);
        Assert.Contains("outputVersion", daemon, StringComparison.Ordinal);
        Assert.Contains("recentOutputTail", daemon, StringComparison.Ordinal);
        Assert.Contains("visibleScreenText", daemon, StringComparison.Ordinal);

        var waitLoopIndex = daemon.IndexOf("while ($null -eq $terminalSignal", StringComparison.Ordinal);
        var idleProbeIndex = daemon.IndexOf("Test-GmBridgeReturnedIdleWithoutTerminalSignal", waitLoopIndex, StringComparison.Ordinal);
        var artifactProbeIndex = daemon.IndexOf("Test-GmBridgeArtifactWritingStall", waitLoopIndex, StringComparison.Ordinal);
        var timeoutIndex = daemon.IndexOf("Timeout after ${elapsed}s", waitLoopIndex, StringComparison.Ordinal);
        Assert.True(waitLoopIndex >= 0, "Expected a terminal wait loop.");
        Assert.True(artifactProbeIndex > waitLoopIndex, "Expected artifact-writing stall detection inside the wait loop.");
        Assert.True(timeoutIndex > artifactProbeIndex, "Expected artifact-writing stall detection before full timeout fallback.");
        Assert.True(artifactProbeIndex > idleProbeIndex, "Expected artifact-writing stall detection to run after the cheaper idle probe.");

        var artifactBranch = daemon[artifactProbeIndex..timeoutIndex];
        Assert.Contains("Stop-GmBridgeAfterTurnTimeout -TurnRequest $turnRequest -ElapsedSeconds $elapsed -Reason \"gm_bridge_artifact_write_stall\"", artifactBranch, StringComparison.Ordinal);
        Assert.Contains("artifactWriteStall = $artifactStall", artifactBranch, StringComparison.Ordinal);
        Assert.Contains("Write-GmCanonicalText -SessionPath $GameSessionPath -Path $errorPath", artifactBranch, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonTurnWait_EmitsEarlyTerminalErrorWhenGmWritesPayloadWithoutTerminalSignal()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("function Test-GmOutputWithoutTerminalSignal", daemon, StringComparison.Ordinal);
        Assert.Contains("gm_output_without_terminal_signal", daemon, StringComparison.Ordinal);
        Assert.Contains("GM wrote turn payload files without a correlated terminal signal", daemon, StringComparison.Ordinal);
        Assert.Contains("changedFiles = $payloadStall.changedFiles", daemon, StringComparison.Ordinal);
        Assert.Contains("gm_output_without_terminal_report.json", daemon, StringComparison.Ordinal);

        var daemonSpec = ReadRepoFile("CLI_Agent_Daemon_Specification.md");
        var taskGuide = ReadRepoFile("TaskGuides/CLI_Step_Main.txt");
        var mainExample = ReadRepoFile("Examples/E_CLI_Step_Main.txt");
        foreach (var gmFacingText in new[] { daemonSpec, taskGuide, mainExample })
        {
            Assert.Contains("gm_output_without_terminal_signal", gmFacingText, StringComparison.Ordinal);
            Assert.Contains("Complete-BoeTurn", gmFacingText, StringComparison.Ordinal);
        }

        var waitLoopIndex = daemon.IndexOf("while ($null -eq $terminalSignal", StringComparison.Ordinal);
        var idleProbeIndex = daemon.IndexOf("Test-GmBridgeReturnedIdleWithoutTerminalSignal", waitLoopIndex, StringComparison.Ordinal);
        var payloadProbeIndex = daemon.IndexOf("Test-GmOutputWithoutTerminalSignal", waitLoopIndex, StringComparison.Ordinal);
        var artifactProbeIndex = daemon.IndexOf("Test-GmBridgeArtifactWritingStall", waitLoopIndex, StringComparison.Ordinal);
        var timeoutIndex = daemon.IndexOf("Timeout after ${elapsed}s", waitLoopIndex, StringComparison.Ordinal);

        Assert.True(waitLoopIndex >= 0, "Expected a terminal wait loop.");
        Assert.True(payloadProbeIndex > waitLoopIndex, "Expected output-without-terminal detection inside the wait loop.");
        Assert.True(payloadProbeIndex > idleProbeIndex, "Expected output-without-terminal detection after the cheaper idle probe.");
        Assert.True(artifactProbeIndex > payloadProbeIndex, "Expected artifact-writing stall detection after concrete payload detection.");
        Assert.True(timeoutIndex > payloadProbeIndex, "Expected output-without-terminal detection before full timeout fallback.");
    }

    [Fact]
    public void DaemonOutputWithoutTerminalWatch_TreatsActiveBridgeOutputAsProgress()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var functionBlock = ExtractFunctionBlock(daemon, "function Test-GmOutputWithoutTerminalSignal");
        Assert.Contains("Get-GmBridgeDiagnosticsSnapshot", functionBlock, StringComparison.Ordinal);
        Assert.Contains("bridgeOutputVersion", functionBlock, StringComparison.Ordinal);
        Assert.Contains("lastBridgeOutputVersion", functionBlock, StringComparison.Ordinal);
        Assert.Contains("$WatchState.lastProgressElapsed = $ElapsedSeconds", functionBlock, StringComparison.Ordinal);

        var progressIndex = functionBlock.IndexOf("$WatchState.lastProgressElapsed = $ElapsedSeconds", StringComparison.Ordinal);
        var stallIndex = functionBlock.IndexOf("$isStalled = (", StringComparison.Ordinal);
        Assert.True(progressIndex >= 0, "Expected changing bridge output to refresh the watchdog progress timestamp.");
        Assert.True(stallIndex > progressIndex, "Expected bridge output progress to be applied before the stall decision.");
    }

    [Fact]
    public void GmOutputGuidance_RequiresActualParagraphBreaksInsteadOfPowerShellTokens()
    {
        const string requiredGuidance = "Never place literal PowerShell newline tokens";
        var sources = new[]
        {
            ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1"),
            ReadRepoFile("TaskGuides/CLI_Step_Main.txt"),
            ReadRepoFile("Examples/E_CLI_Step_Main.txt"),
            ReadRepoFile("BookOfEternityClient/Launcher/CLI_Launch_Script.md"),
            ReadRepoFile("BookOfEternityClient/Launcher/Generate_CLI_Launch_Script.ps1")
        };

        foreach (var source in sources)
            Assert.Contains(requiredGuidance, source, StringComparison.Ordinal);
    }

    [Fact]
    public void MortalBootstrapGuidance_UsesStructuredGmAuthorityAndPreservesOpeningWorldEvent()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        Assert.Contains("structuredGmAuthority", daemon, StringComparison.Ordinal);
        Assert.Contains("playerAuthoredStart is narrative context", daemon, StringComparison.Ordinal);
        Assert.Contains("worldEventRequirements", daemon, StringComparison.Ordinal);
        Assert.Contains("playerProgression", daemon, StringComparison.Ordinal);
        Assert.Contains("carryingRules", daemon, StringComparison.Ordinal);
        Assert.Contains("factionMechanics", daemon, StringComparison.Ordinal);
        Assert.Contains("experience.json is an empty structural object", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("starterCompetencyRequirements", daemon, StringComparison.Ordinal);
        Assert.DoesNotContain("preMaterializedBaselineFiles includes game_state/npcs/npc_core.json", daemon, StringComparison.Ordinal);

        var gmFacingSources = new[]
        {
            ReadRepoFile("CLI_Agent_Daemon_Specification.md"),
            ReadRepoFile("TaskGuides/CLI_Step_Main.txt"),
            ReadRepoFile("Examples/E_CLI_Step_Main.txt"),
            ReadRepoFile("BookOfEternityClient/Launcher/CLI_Launch_Script.md"),
            ReadRepoFile("BookOfEternityClient/Launcher/Generate_CLI_Launch_Script.ps1")
        };

        foreach (var source in gmFacingSources)
        {
            Assert.Contains("structuredGmAuthority", source, StringComparison.Ordinal);
            Assert.Contains("worldEventRequirements", source, StringComparison.Ordinal);
            Assert.Contains("playerProgression", source, StringComparison.Ordinal);
            Assert.Contains("carryingRules", source, StringComparison.Ordinal);
            Assert.Contains("factionMechanics", source, StringComparison.Ordinal);
            Assert.DoesNotContain("starterCompetencyRequirements", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void DaemonTurnTimeout_ShutsDownBridgeBeforeWritingTimeoutTerminalError()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("function Stop-GmBridgeAfterTurnTimeout", daemon, StringComparison.Ordinal);
        Assert.Contains("shutdown-bridge", daemon, StringComparison.Ordinal);
        Assert.Contains("gm_timeout_bridge_cleanup.json", daemon, StringComparison.Ordinal);
        Assert.Contains("timeoutBridgeCleanup = $timeoutBridgeCleanup", daemon, StringComparison.Ordinal);

        var waitLoopIndex = daemon.IndexOf("while ($null -eq $terminalSignal", StringComparison.Ordinal);
        var timeoutBranchIndex = daemon.IndexOf("if ($TurnTimeout -gt 0 -and $elapsed -ge $TurnTimeout -and $null -eq $terminalSignal)", waitLoopIndex, StringComparison.Ordinal);
        var cleanupIndex = daemon.IndexOf("$timeoutBridgeCleanup = Stop-GmBridgeAfterTurnTimeout", timeoutBranchIndex, StringComparison.Ordinal);
        var sourceFenceIndex = daemon.IndexOf("Test-GmPromptSourceCurrent -Path $RequestPath -Hash $pendingSnapshot.Hash", cleanupIndex, StringComparison.Ordinal);
        var setErrorIndex = daemon.IndexOf("Write-GmCanonicalText -SessionPath $GameSessionPath -Path $errorPath -Value ($timeoutSignal", timeoutBranchIndex, StringComparison.Ordinal);

        Assert.True(waitLoopIndex >= 0, "Expected a terminal wait loop.");
        Assert.True(timeoutBranchIndex > waitLoopIndex, "Expected full turn timeout branch after the wait loop.");
        Assert.True(cleanupIndex > timeoutBranchIndex, "Expected timeout branch to isolate the GM bridge.");
        Assert.True(sourceFenceIndex > cleanupIndex && setErrorIndex > sourceFenceIndex,
            "Daemon must isolate the stale bridge and recheck the same original source before publishing turn_error.json.");
    }

    [Fact]
    public void DaemonStatus_PublishesConfiguredTurnTimeoutForClientTerminalWait()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        var statusFunction = ExtractFunctionBlock(daemon, "function Write-DaemonStatus");

        Assert.Contains("turnTimeoutSeconds = $TurnTimeout", statusFunction, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonTurnDispatch_OnlyNonDeferredTimeoutPublishesTerminalError()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("$script:BridgeDispatchMaxWaitSeconds", daemon, StringComparison.Ordinal);
        Assert.Contains("[int]$MaxWaitSeconds = 0", daemon, StringComparison.Ordinal);
        Assert.Contains("bridge-dispatch-timeout", daemon, StringComparison.Ordinal);
        Assert.Contains("gm_bridge_dispatch_unavailable", daemon, StringComparison.Ordinal);
        Assert.Contains("GM bridge did not accept dispatch before the dispatch timeout.", daemon, StringComparison.Ordinal);

        var dispatchFunction = ExtractFunctionBlock(daemon, "function Dispatch-WithRetry");
        Assert.Contains("Complete-GmPromptDispatch 'bridge-dispatch-timeout'", dispatchFunction, StringComparison.Ordinal);
        Assert.Contains("'not-written'", dispatchFunction, StringComparison.Ordinal);
        Assert.Contains("Test-GmPromptDispatchPaused $dispatchDiagnostics", daemon, StringComparison.Ordinal);

        var dispatchIndex = daemon.IndexOf("$dispatchDiagnostics = Dispatch-WithRetry -Message $message", StringComparison.Ordinal);
        var timeoutBranchIndex = daemon.IndexOf("$dispatchDiagnostics.Status -eq \"bridge-dispatch-timeout\"", dispatchIndex, StringComparison.Ordinal);
        var waitLoopIndex = daemon.IndexOf("while ($null -eq $terminalSignal", dispatchIndex, StringComparison.Ordinal);
        Assert.True(dispatchIndex >= 0, "Expected turn dispatch call.");
        Assert.True(timeoutBranchIndex > dispatchIndex, "Expected bridge-dispatch timeout handling after dispatch returns.");
        Assert.True(waitLoopIndex > timeoutBranchIndex, "Expected bridge-dispatch timeout handling before terminal wait loop.");

        var timeoutBranch = daemon[timeoutBranchIndex..waitLoopIndex];
        var deferredIndex = timeoutBranch.IndexOf("return @{ OrdinaryDeferredOperation = $dispatchDiagnostics.FrozenOperation }", StringComparison.Ordinal);
        var terminalIndex = timeoutBranch.IndexOf("Write-GmCanonicalText -SessionPath $GameSessionPath -Path $errorPath", StringComparison.Ordinal);
        Assert.True(deferredIndex >= 0 && terminalIndex > deferredIndex,
            "A proved zero-write busy/not-ready dispatch defers before the genuine terminal-error branch.");
        Assert.Contains("$delivery.disposition -ceq 'not-written' -and $delivery.reason -cin @('busy','not-ready')", timeoutBranch[..deferredIndex], StringComparison.Ordinal);
        Assert.DoesNotContain("Add-ObservedTerminalRequestKey", timeoutBranch[..deferredIndex], StringComparison.Ordinal);
        Assert.Contains("Add-ObservedTerminalRequestKey -Key $turnRequestKey", timeoutBranch[terminalIndex..], StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonStartup_UsesSessionLocalStatusAndRefusesActivePeer()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("$DaemonStatusFile", daemon, StringComparison.Ordinal);
        Assert.Contains("gm_daemon_status.json", daemon, StringComparison.Ordinal);
        Assert.Contains("function Test-DaemonProcessAlive", daemon, StringComparison.Ordinal);
        Assert.Contains("function Assert-SingleDaemonInstance", daemon, StringComparison.Ordinal);
        Assert.Contains("GM daemon already running for this game_session", daemon, StringComparison.Ordinal);
        Assert.Contains("Write-DaemonStatus", daemon, StringComparison.Ordinal);
        Assert.Contains("heartbeatAtUtc", daemon, StringComparison.Ordinal);
    }

    [Fact]
    public void DaemonStatus_RecoversAfterSessionResetAndTurnCompletion()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var heartbeatBlock = ExtractFunctionBlock(daemon, "function Update-DaemonHeartbeat");
        var turnBlock = ExtractFunctionBlock(daemon, "function Process-TurnCore {");

        Assert.Contains("Test-GmDaemonPath $DaemonStatusFile", heartbeatBlock, StringComparison.Ordinal);
        Assert.Contains("$reason = if (!$statusExists) { 'status_file_missing' }", heartbeatBlock, StringComparison.Ordinal);
        Assert.Contains("Write-DaemonStatus -Status 'running' -Reason $reason -IdleGeneration $IdleObservation.generation", heartbeatBlock, StringComparison.Ordinal);
        Assert.Contains("Write-DaemonStatus -Status 'running' -Reason $reason", heartbeatBlock, StringComparison.Ordinal);

        var finallyIndex = turnBlock.IndexOf("finally {", StringComparison.Ordinal);
        var statusIndex = turnBlock.IndexOf("Write-DaemonStatus -Status \"running\" -Reason \"turn_processing_finished\"", StringComparison.Ordinal);
        var releaseIndex = turnBlock.IndexOf("$script:IsProcessing = $false", finallyIndex, StringComparison.Ordinal);

        Assert.True(finallyIndex >= 0, "Expected Process-Turn finally block.");
        Assert.True(statusIndex > finallyIndex, "Expected Process-Turn to republish daemon status in finally.");
        Assert.True(releaseIndex > statusIndex, "Expected status publication before Process-Turn releases processing state.");
    }

    [Fact]
    public void DaemonStatus_RefreshesWhileWaitingForGmTurnResponse()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var processingHeartbeatBlock = ExtractFunctionBlock(daemon, "function Update-DaemonProcessingHeartbeat");
        var turnBlock = ExtractFunctionBlock(daemon, "function Process-TurnCore {");

        Assert.Contains("Write-DaemonStatus -Status \"processing\" -Reason \"turn_processing_waiting\"", processingHeartbeatBlock, StringComparison.Ordinal);
        Assert.Contains("-CurrentTurnNumber $TurnNumber", processingHeartbeatBlock, StringComparison.Ordinal);
        Assert.Contains("-TurnElapsedSeconds $ElapsedSeconds", processingHeartbeatBlock, StringComparison.Ordinal);

        var waitLogIndex = turnBlock.IndexOf("Write-Log \"  Waiting... (${elapsed}s)\"", StringComparison.Ordinal);
        var heartbeatIndex = turnBlock.IndexOf("Update-DaemonProcessingHeartbeat -TurnNumber $turnNumber -ElapsedSeconds $elapsed", StringComparison.Ordinal);

        Assert.True(waitLogIndex >= 0, "Expected Process-Turn to log long GM waits.");
        Assert.True(heartbeatIndex > waitLogIndex, "Expected Process-Turn to refresh daemon status whenever it reports a long GM wait.");
    }

    [Fact]
    public void DaemonTurnCounter_IncrementsOnlyForAcceptedTurnProcessing()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var turnBlock = ExtractFunctionBlock(daemon, "function Process-TurnCore {");

        var counterIndex = turnBlock.IndexOf("$script:TurnCount++", StringComparison.Ordinal);
        var duplicateGuardIndex = turnBlock.IndexOf("if (Test-ObservedTerminalRequestKey -Key $turnRequestKey)", StringComparison.Ordinal);
        var staleSnapshotGuardIndex = turnBlock.IndexOf("if (-not (Test-TurnRequestHasPendingSnapshotContext -TurnRequest $turnRequest -RequestPath $RequestPath -ExpectedSourceHash $pendingSnapshot.Hash -SamplingMismatch ([ref]$samplingMismatch)))", StringComparison.Ordinal);
        var turnLogIndex = turnBlock.IndexOf("Write-Log \"Turn #${turnNumber}:", StringComparison.Ordinal);

        Assert.True(counterIndex >= 0, "Expected Process-Turn to increment the daemon turn counter.");
        Assert.True(duplicateGuardIndex >= 0, "Expected Process-Turn to ignore already observed terminal request keys.");
        Assert.True(staleSnapshotGuardIndex > duplicateGuardIndex, "Expected stale snapshot guard after duplicate request guard.");
        Assert.True(
            counterIndex > staleSnapshotGuardIndex,
            "Daemon turn counter must not count duplicate or stale watcher hits as processed GM turns.");
        Assert.True(
            counterIndex < turnLogIndex,
            "Daemon turn counter should increment immediately before the accepted turn is logged and processed.");
    }

    [Fact]
    public void DaemonWatchers_SignalOnlyAndRetainStartupAndPollingConsumers()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1").ReplaceLineEndings("\n");
        foreach (var name in new[] { "qteEffectResolutionAction", "action", "repairAction", "terminalProtocolFailureAction" })
        {
            var begin = daemon.IndexOf("$" + name + " = {", StringComparison.Ordinal);
            Assert.True(begin >= 0);
            var end = daemon.IndexOf("\n}", begin, StringComparison.Ordinal);
            Assert.True(end > begin);
            var callback = daemon[begin..end];
            Assert.Contains("$Event.MessageData.Set()", callback, StringComparison.Ordinal);
            Assert.DoesNotContain("Process-", callback, StringComparison.Ordinal);
            Assert.DoesNotContain("Invoke-Gm", callback, StringComparison.Ordinal);
        }
        var loop = daemon[daemon.IndexOf("# Main loop", StringComparison.Ordinal)..];
        foreach (var consumer in new[] { "Process-QteEffectResolutionRequest", "Process-Turn", "Process-RepairRequest", "Process-TerminalProtocolFailureRequest" })
        {
            Assert.Contains(consumer, loop, StringComparison.Ordinal);
            var startup = daemon[daemon.IndexOf("Watching: $InputDir", StringComparison.Ordinal)..daemon.IndexOf("# Main loop", StringComparison.Ordinal)];
            Assert.Contains(consumer, startup, StringComparison.Ordinal);
        }
        Assert.Contains("Start-Sleep -Milliseconds $PollingInterval", loop, StringComparison.Ordinal);
        Assert.Contains("Unregister-Event -SubscriptionId", daemon, StringComparison.Ordinal);
        var acquisition = daemon.IndexOf("$qteEffectResolutionWatcher = New-Object", StringComparison.Ordinal);
        var guardedStart = daemon.LastIndexOf("try {", acquisition, StringComparison.Ordinal);
        Assert.True(guardedStart > daemon.IndexOf("Assert-SingleDaemonInstance\n", StringComparison.Ordinal));
        Assert.Contains("$daemonWatcherSubscriptions.Add([pscustomobject]", daemon, StringComparison.Ordinal);
        var cleanupStart = daemon.IndexOf("\nfunction Stop-GmDaemonWatcherResources {", StringComparison.Ordinal);
        Assert.True(cleanupStart >= 0);
        var cleanupEnd = daemon.IndexOf("\n}\n\nAssert-SingleDaemonInstance", cleanupStart, StringComparison.Ordinal);
        Assert.True(cleanupEnd > cleanupStart, "Expected the final cleanup function to end before daemon startup.");
        var cleanup = daemon[cleanupStart..(cleanupEnd + 2)];
        var disableIndex = cleanup.IndexOf("EnableRaisingEvents = $false", StringComparison.Ordinal);
        var unregisterIndex = cleanup.IndexOf("Unregister-Event", StringComparison.Ordinal);
        var removeJobIndex = cleanup.IndexOf("Remove-Job", StringComparison.Ordinal);
        var disposeSignalIndex = cleanup.IndexOf("$Signal.Dispose()", StringComparison.Ordinal);
        Assert.True(disableIndex >= 0 && unregisterIndex > disableIndex);
        Assert.True(removeJobIndex > unregisterIndex && disposeSignalIndex > removeJobIndex);
        Assert.Contains("$failures.Add", cleanup, StringComparison.Ordinal);

    }

    [Fact]
    public void DaemonLifecycle_PreservesWatcherAndReportsFatalDiagnostics()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("gm_daemon_fatal_error.json", daemon, StringComparison.Ordinal);
        Assert.Contains("function New-DaemonErrorPayload", daemon, StringComparison.Ordinal);
        Assert.Contains("function Write-DaemonJsonFileBestEffort", daemon, StringComparison.Ordinal);
        Assert.Contains("function Write-DaemonFatalReport", daemon, StringComparison.Ordinal);
        Assert.Contains("fatalError", daemon, StringComparison.Ordinal);
        Assert.Contains("lastLoopError", daemon, StringComparison.Ordinal);
        Assert.Contains("Main loop error recovered", daemon, StringComparison.Ordinal);
        Assert.Contains("main_loop_error_recovered", daemon, StringComparison.Ordinal);
        Assert.Contains("Fatal daemon error", daemon, StringComparison.Ordinal);
        Assert.Contains("Write-DaemonStatus -Status \"failed\" -FatalError $script:DaemonFatalError", daemon, StringComparison.Ordinal);

        var mainLoopIndex = daemon.IndexOf("while ($true)", StringComparison.Ordinal);
        var recoveredErrorIndex = daemon.IndexOf("Main loop error recovered", StringComparison.Ordinal);
        var fatalErrorIndex = daemon.IndexOf("Fatal daemon error", StringComparison.Ordinal);
        Assert.True(mainLoopIndex >= 0, "Expected daemon main loop.");
        Assert.True(recoveredErrorIndex > mainLoopIndex, "Expected recoverable loop error handling inside or after the daemon loop.");
        Assert.True(fatalErrorIndex > recoveredErrorIndex, "Expected fatal diagnostics outside the recoverable polling loop.");
    }

    [Fact]
    public void DaemonTerminalSignalConflict_PrefersRealSuccessOverDaemonTimeoutArtifact()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");

        Assert.Contains("harnessSource = \"gm_daemon_timeout\"", daemon, StringComparison.Ordinal);
        Assert.Contains("Resolve-DaemonTimeoutTerminalConflict", daemon, StringComparison.Ordinal);
        Assert.Contains("Removed stale daemon timeout terminal signal artifact", daemon, StringComparison.Ordinal);
        Assert.Contains("$matchedSignals.Count -gt 1", daemon, StringComparison.Ordinal);
        Assert.Contains("return $resolvedTimeoutConflict", daemon, StringComparison.Ordinal);
    }

    [Fact]
    public void LauncherConfigDefaults_UseForceWhenAddingMissingProperties()
    {
        var daemon = ReadRepoFile("BookOfEternityClient/game_master_daemon.ps1");
        var launcher = ReadRepoFile("BookOfEternityClient/Launcher/bookofeternity.ps1");

        Assert.Contains("Add-Member -NotePropertyName $key -NotePropertyValue $defaults[$key] -Force", daemon, StringComparison.Ordinal);
        Assert.Contains("Add-Member -NotePropertyName $key -NotePropertyValue $defaults[$key] -Force", launcher, StringComparison.Ordinal);
    }

    private static (int ExitCode, string StdOut, string StdErr) RunPowerShell(string command) =>
        GmHelperContractScenario.RunOwnedAsync(command).GetAwaiter().GetResult();

    /// <summary>
    /// Starts the real daemon, retaining the existing Windows shell unless a test opts into another installed shell.
    /// </summary>
    /// <param name="session">
    /// The independent session directory owned by the calling test.
    /// </param>
    /// <param name="logPath">
    /// The test-owned daemon log path.
    /// </param>
    /// <param name="powerShellExecutable">
    /// The installed PowerShell executable; existing callers keep Windows PowerShell.
    /// </param>
    /// <returns>
    /// The daemon process whose lifetime belongs to the calling test.
    /// </returns>
    private static Process StartDaemon(string session, string logPath, string powerShellExecutable = "powershell.exe")
    {
        var daemonPath = Path.Combine(LocateRepoRoot(), "BookOfEternityClient", "game_master_daemon.ps1");
        return Process.Start(new ProcessStartInfo
        {
            FileName = powerShellExecutable,
            Arguments = string.Join(
                " ",
                "-NoLogo",
                "-NoProfile",
                "-ExecutionPolicy Bypass",
                "-File " + QuoteProcessArgument(daemonPath),
                "-GameSessionPath " + QuoteProcessArgument(session),
                "-PollingInterval 5000",
                "-TurnTimeout 1",
                "-LogFile " + QuoteProcessArgument(logPath)),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        }) ?? throw new InvalidOperationException("Failed to start game_master_daemon.ps1.");
    }

    private static void StopProcess(Process? process)
    {
        if (process is { HasExited: false })
        {
            try { process.Kill(entireProcessTree: true); } catch { /* ignored */ }
        }

        process?.Dispose();
    }

    private static bool WaitForFileContaining(string path, string expectedText, Process? process, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (TryReadFileContaining(path, expectedText))
            {
                return true;
            }

            if (process is { HasExited: true })
            {
                return TryReadFileContaining(path, expectedText);
            }

            Thread.Sleep(100);
        }

        return false;
    }

    private static bool TryReadFileContaining(string path, string expectedText)
    {
        try
        {
            return File.Exists(path) &&
                File.ReadAllText(path, Encoding.UTF8).Contains(expectedText, StringComparison.Ordinal);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string ReadProcessOutput(Process? process)
    {
        if (process == null)
        {
            return "Process was not started.";
        }

        if (!process.HasExited)
        {
            return "Process is still running.";
        }

        return process.StandardError.ReadToEnd() + process.StandardOutput.ReadToEnd();
    }

    private static void WriteDaemonConfig(string session)
    {
        File.WriteAllText(
            Path.Combine(session, "config.json"),
            """
            {
              "GmBridgeEnabled": false,
              "GmBridgeBackend": "Disabled"
            }
            """,
            Encoding.UTF8);
    }

    private static void WriteDaemonPendingTurnSnapshot(
        string session,
        string sessionId,
        string requestId,
        int turnNumber)
    {
        var control = Path.Combine(session, "game_state", "control");
        Directory.CreateDirectory(control);

        var manifest = new DaemonPendingTurnSnapshotManifest
        {
            SessionId = sessionId,
            RequestId = requestId,
            TurnNumber = turnNumber
        };

        manifest.ManifestPayloadHash = PendingTurnSnapshotAuthority.ComputeManifestPayloadHash(
            manifest,
            PendingTurnSnapshotManifestJsonOptions,
            static snapshotManifest => snapshotManifest.ManifestPayloadHash,
            static (snapshotManifest, hash) => snapshotManifest.ManifestPayloadHash = hash);

        File.WriteAllText(
            Path.Combine(control, "pending_turn_snapshot.json"),
            JsonSerializer.Serialize(manifest, PendingTurnSnapshotManifestJsonOptions),
            Encoding.UTF8);

        var authorityJson = PendingTurnSnapshotAuthority.CreateDetachedAuthorityJson(
            manifest,
            PendingTurnSnapshotManifestJsonOptions,
            static snapshotManifest => snapshotManifest.ManifestPayloadHash,
            static (snapshotManifest, hash) => snapshotManifest.ManifestPayloadHash = hash,
            static snapshotManifest => snapshotManifest.SessionId,
            static snapshotManifest => snapshotManifest.RequestId,
            static snapshotManifest => snapshotManifest.TurnNumber,
            static snapshotManifest => snapshotManifest.Files,
            static snapshotManifest => snapshotManifest.SnapshotFileHashes,
            static snapshotManifest => snapshotManifest.ClientOwnedValidationHashes,
            static snapshotManifest => snapshotManifest.RollbackBaselineFiles,
            static snapshotManifest => snapshotManifest.SourceLabel,
            static snapshotManifest => snapshotManifest.RollbackBackups,
            relativePath => ReadSessionRelativeFileBytes(session, relativePath));

        File.WriteAllText(
            Path.Combine(control, "pending_turn_snapshot.authority.json"),
            authorityJson,
            Encoding.UTF8);
    }

    private static byte[]? ReadSessionRelativeFileBytes(string session, string relativePath)
    {
        if (!PendingTurnSnapshotAuthority.IsSafeRelativePath(relativePath))
            return null;

        var fullPath = Path.Combine(session, relativePath.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(fullPath) ? File.ReadAllBytes(fullPath) : null;
    }

    private static readonly JsonSerializerOptions PendingTurnSnapshotManifestJsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    private static void WriteQteEffectResolutionRequest(string session)
    {
        File.WriteAllText(
            Path.Combine(session, "input", "qte_effect_resolution_request.json"),
            """
            {
              "schemaVersion": 1,
              "requestKind": "qte_deferred_effect_resolution",
              "sessionId": "test-session",
              "sessionGeneration": "generation_test_7",
              "continuationId": "qte_continuation_001",
              "requestId": "qte_effect_request_001",
              "waveId": "qte_effect_wave_001",
              "waveOrdinal": 0,
              "acceptedSourceTurn": 42,
              "qteId": "qte_offer_001",
              "selectedTerminalFingerprint": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
              "pendingStateFingerprint": "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
              "fullTurnFingerprint": "sha256:cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc",
              "semanticTurnFingerprint": "sha256:dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd",
              "safePacket": {
                "schemaVersion": 2,
                "kind": "bounded_resource_resolution",
                "requests": [
                  {
                    "requestId": "resource_resolution_001",
                    "sourceLabel": "Кровоточащая рана",
                    "targetLabel": "герой",
                    "resourceLabel": "Здоровье",
                    "operationLabel": "урон",
                    "allowedResults": [
                      { "resultKind": "narrated_no_state_change" },
                      {
                        "resultKind": "resource_delta",
                        "amountInstruction": "от 0 до 5"
                      }
                    ],
                    "requiredCompanions": [],
                    "fullTurnResubmissionRequired": true,
                    "instruction": "Верните один разрешённый результат и краткую внутриигровую причину."
                  }
                ]
              }
            }
            """,
            Encoding.UTF8);
    }

    private sealed class DaemonPendingTurnSnapshotManifest
    {
        public string SessionId { get; set; } = string.Empty;
        public string RequestId { get; set; } = string.Empty;
        public int TurnNumber { get; set; }
        public string ManifestPayloadHash { get; set; } = string.Empty;
        public Dictionary<string, string> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> SnapshotFileHashes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> ClientOwnedValidationHashes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> RollbackBackups { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> RollbackBaselineFiles { get; set; } = new();
        public string SourceLabel { get; set; } = "daemon-test";
    }

    private static string QuotePowerShell(string value) =>
        "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string QuoteProcessArgument(string value) =>
        "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static string ReadRepoFile(string relativePath)
    {
        var root = LocateRepoRoot();
        return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
    }

    private static string ExtractFunctionBlock(string text, string functionHeader)
    {
        var start = text.IndexOf(functionHeader, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Expected {functionHeader}.");

        var nextFunction = text.IndexOf("\nfunction ", start + functionHeader.Length, StringComparison.Ordinal);
        Assert.True(nextFunction > start, $"Expected another function after {functionHeader}.");
        return text[start..nextFunction];
    }

    private static string ExtractTemplateBlock(string text, string relativePath)
    {
        var marker = "-RelativePath \"" + relativePath + "\"";
        var start = text.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Expected template {relativePath}.");

        var contentStart = text.IndexOf("-Content @'", start, StringComparison.Ordinal);
        Assert.True(contentStart > start, $"Expected content here-string for template {relativePath}.");
        var bodyStart = text.IndexOf('\n', contentStart);
        Assert.True(bodyStart > contentStart, $"Expected template body for {relativePath}.");

        var end = text.IndexOf("\n'@", bodyStart, StringComparison.Ordinal);
        Assert.True(end > bodyStart, $"Expected template terminator for {relativePath}.");
        return text[bodyStart..end];
    }

    private static string ExtractHereStringBodyByNeedle(string text, string bodyNeedle)
    {
        var start = text.IndexOf(bodyNeedle, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Expected here-string body containing {bodyNeedle}.");

        var end = text.IndexOf("\n'@", start, StringComparison.Ordinal);
        Assert.True(end > start, $"Expected here-string terminator after {bodyNeedle}.");
        return text[start..end];
    }

    private static string LocateRepoRoot()
    {
        return TestRepoPaths.RepoRoot;
    }
}
