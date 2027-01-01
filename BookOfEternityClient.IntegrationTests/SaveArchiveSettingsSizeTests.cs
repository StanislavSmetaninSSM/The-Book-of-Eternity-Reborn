using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
namespace BookOfEternityClient.Tests;

[Trait("Category", "ProcessIntegration")]
public sealed class SaveArchiveSettingsSizeTests : IDisposable
{
    private const string Config = "config.json";
    private const string OldOnly = "lore/settings-old-live.txt";
    private const int FormerLimit = 64 * 1024 * 1024;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-save-config-size-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    private readonly StateManager _state;
    private readonly PortableSaveFixture.CaptureLogger _logger = new();

    public SaveArchiveSettingsSizeTests()
    {
        Directory.CreateDirectory(_root);
        _files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        _state = PortableSaveFixture.Seed(_files);
    }

    [Fact]
    public Task ActualWriterSmallConfigurationPreservesLocalPreference() =>
        VerifyAsync(false, true, true);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public Task ActualWriterLargeConfigurationPreservesUnrelatedBytesAndLocalPreference(bool utf16, bool differs) =>
        VerifyAsync(true, utf16, differs);

    private async Task VerifyAsync(bool large, bool utf16, bool differs)
    {
        var source = _files.ResolvePath(Config);
        var expected = _files.ResolvePath("expected-config.bin");
        var size = large ? 70 * 1024 * 1024 : 0;
        const bool archived = true;
        var current = differs ? !archived : archived;
        WriteConfig(source, archived, "en", utf16, size);
        WriteConfig(expected, current, "en", utf16, size);
        var originalLength = new FileInfo(source).Length;
        var originalHash = await HashAsync(source);
        var expectedLength = new FileInfo(expected).Length;
        var expectedHash = await HashAsync(expected);
        Assert.Equal(large, originalLength > FormerLimit);
        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("config-layout", "Actual writer configuration layout"),
            string.Join(Environment.NewLine, _logger.Errors));
        var zip = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        var archiveHash = await HashAsync(zip);
        using (var archive = ZipFile.OpenRead(zip))
        {
            var member = archive.GetEntry(Config)!;
            Assert.Equal(originalLength, member.Length);
            using (var payload = member.Open())
                Assert.Equal(originalHash, Convert.ToHexString(await SHA256.HashDataAsync(payload)));
            using var manifestStream = archive.GetEntry("save_manifest.json")!.Open();
            using var manifest = JsonDocument.Parse(manifestStream);
            var row = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(),
                item => item.GetProperty("path").GetString() == Config);
            Assert.Equal(originalLength, row.GetProperty("length").GetInt64());
            Assert.Equal(originalHash, row.GetProperty("sha256").GetString(), ignoreCase: true);
        }
        WriteConfig(source, current, "ru", false, 0);
        var oldHash = await HashAsync(source);
        await _files.WriteFileAtomicAsync(OldOnly, "old live");
        var generation = File.ReadAllBytes(_files.SessionGenerationPath);
        Exception? raw;
        using (var input = File.OpenRead(zip))
            raw = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(input));
        var listed = await service.GetAvailableSavesAsync("saves/manual_saves");
        var outcome = await service.LoadGameWithOutcomeAsync(zip);
        Console.WriteLine($"CONFIG_LAYOUT bytes={originalLength} UTF16={utf16} differs={differs} raw={raw?.Message ?? "accepted"} listed={listed.Count} disposition={outcome.Disposition} failure={outcome.Failure?.Message}");
        Assert.Equal(archiveHash, await HashAsync(zip));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
        if (outcome.Disposition == LoadReplacementDisposition.NotLoaded)
        {
            Assert.Equal(oldHash, await HashAsync(source));
            Assert.Equal(generation, File.ReadAllBytes(_files.SessionGenerationPath));
            Assert.Equal("old live", await _files.ReadFileAsync(OldOnly));
        }
        Assert.Null(raw);
        Assert.Single(listed);
        Assert.Equal(LoadReplacementDisposition.Committed, outcome.Disposition);
        Assert.NotNull(outcome.EstablishedGeneration);
        Assert.Null(outcome.Failure);
        Assert.False(outcome.NeedsFollowUp);
        Assert.False(outcome.ContinuationBlocked);
        Assert.False(generation.AsSpan().SequenceEqual(File.ReadAllBytes(_files.SessionGenerationPath)));
        Assert.False(_files.FileExists(OldOnly));
        Assert.Equal(expectedLength, new FileInfo(source).Length);
        Assert.Equal(expectedHash, await HashAsync(source));
        Assert.Equal("en", _state.Settings.Language);
        Assert.Equal(current, _state.Settings.MortalIndependentReviewerEnabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task DetachedConfigurationCannotChangeOriginal(bool manifested) =>
        VerifyDetachedOriginalAsync(true, manifested);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AbsentConfigurationCannotBeIntroducedInDetachedStage(bool manifested) =>
        VerifyDetachedOriginalAsync(false, manifested);

    private async Task VerifyDetachedOriginalAsync(bool present, bool manifested)
    {
        var source = _files.ResolvePath(Config);
        if (present) WriteConfig(source, true, "en", true, 0);
        else if (File.Exists(source)) File.Delete(source);
        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("config-drift", "Configuration original"),
            string.Join(Environment.NewLine, _logger.Errors));
        var zip = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            Assert.Equal(present, archive.GetEntry(Config) != null);
            if (!manifested) archive.GetEntry("save_manifest.json")!.Delete();
        }
        var archiveHash = await HashAsync(zip);
        WriteConfig(source, false, "ru", false, 0);
        var liveHash = await HashAsync(source);
        var generation = File.ReadAllBytes(_files.SessionGenerationPath);
        await _files.WriteFileAtomicAsync(OldOnly, "old live");
        int extracted = 0, prepared = 0;
        var loader = new SaveLoadService(_files, _state, _logger, new SaveLoadServiceHooks
        {
            AfterLoadArchiveExtractedAsync = stage =>
            {
                // Valid but unauthorized detached original change.
                WriteConfig(Path.Combine(stage, Config), true, "de", false, 0);
                extracted++;
                return Task.CompletedTask;
            },
            BeforeLoadLeaseAcquisitionAsync = () => { prepared++; return Task.CompletedTask; }
        });
        var outcome = await loader.LoadGameWithOutcomeAsync(zip);
        Console.WriteLine($"CONFIG_DRIFT present={present} manifested={manifested} extracted={extracted} prepared={prepared} disposition={outcome.Disposition} failure={outcome.Failure?.Message}");
        Assert.Equal(1, extracted);
        Assert.Equal(archiveHash, await HashAsync(zip));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
        Assert.Equal(LoadReplacementDisposition.NotLoaded, outcome.Disposition);
        Assert.Equal(0, prepared);
        Assert.NotNull(outcome.Failure);
        // Existing complete scratch-namespace validation already refuses an
        // unexpected absent member; do not mistitle its generic diagnosis as
        // a causal old authority failure. Present drift must identify config.
        if (present)
            Assert.Contains(Config, outcome.Failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(generation, File.ReadAllBytes(_files.SessionGenerationPath));
        Assert.Equal(liveHash, await HashAsync(source));
        Assert.Equal("old live", await _files.ReadFileAsync(OldOnly));
    }

    // Legal layout stress: preserve encoding, BOM, spelling, escaped value,
    // unknown nested property, CRLF and exact whitespace beyond former cap.
    private static void WriteConfig(string path, bool enabled, string language, bool utf16, int extraBytes)
    {
        Encoding encoding = utf16 ? Encoding.Unicode : new UTF8Encoding(true);
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        file.Write(encoding.GetPreamble());
        var value = enabled ? "true" : "false";
        var prefix = "{\r\n  \"language\": \"" + language + "\", \"unrelated\": { \"строка\": \"данные\\u0020x\" },\r\n  \"MortalIndependentReviewerEnabled\": " + value + "\r\n}";
        file.Write(encoding.GetBytes(prefix));
        var block = encoding.GetBytes(new string(' ', (64 * 1024) / (utf16 ? 2 : 1)));
        for (var offset = 0; offset < extraBytes; offset += block.Length)
            file.Write(block, 0, Math.Min(block.Length, extraBytes - offset));
        file.Write(encoding.GetBytes("\r\n"));
    }

    private static async Task<string> HashAsync(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(file));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
