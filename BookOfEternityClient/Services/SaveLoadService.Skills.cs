using System.IO.Compression;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

public partial class SaveLoadService
{
    private sealed record SkillArchiveAdmission(ArchiveMemberIdentity? Active, ArchiveMemberIdentity? Mastery,
        string? ActiveSourcePath = null, string? MasterySourcePath = null);
    private static ArchiveMemberIdentity? SkillIdentity(SkillClosureStreamProjection.Result? source)
    {
        if (source == null) return null;
        return new ArchiveMemberIdentity(source.Length, source.Sha256 ??
            throw new InvalidDataException("Canonical skill closure admission has no complete original fingerprint."));
    }

    private async Task<SkillArchiveAdmission?> ValidateCanonicalSkillMasteryForSaveAsync(
        FileSystemManager.CanonicalWriteLease lease, bool streamOrdinary)
    {
        if (!streamOrdinary)
        {
            RequireCanonicalSkillMasteryClosure(
                await ReadCanonicalStateForSaveAsync(lease, ValidationService.CanonicalActiveSkillsPath),
                await ReadCanonicalStateForSaveAsync(lease, ValidationService.CanonicalSkillMasteryPath));
            return null;
        }
        var active = await ReadOrdinarySkillMemberAsync(lease, ValidationService.CanonicalActiveSkillsPath, mastery: false);
        var mastery = await ReadOrdinarySkillMemberAsync(lease, ValidationService.CanonicalSkillMasteryPath, mastery: true);
        RequireCanonicalSkillMasteryClosure(active.Result?.Json, mastery.Result?.Json);
        return new(SkillIdentity(active.Result), SkillIdentity(mastery.Result), active.SourcePath, mastery.SourcePath);
    }

    // Preserve a unique case alias accepted by archive Load on Linux. Only
    // when the canonical member is absent, inspect the fixed player directory
    // level of the ordinary archive namespace. The actual opened alias remains
    // bound to the same lease and exact archive-copy identity.
    private async Task<(SkillClosureStreamProjection.Result? Result, string? SourcePath)>
        ReadOrdinarySkillMemberAsync(FileSystemManager.CanonicalWriteLease lease, string path, bool mastery)
    {
        var result = await SkillClosureStreamProjection.ReadOrdinaryAsync(_fs, lease, path, mastery);
        if (result != null) return (result, path);
        if (!OperatingSystem.IsLinux()) return (null, null);

        var gameState = _fs.ResolvePath(GameStateDirectory);
        if (!Directory.Exists(gameState) || FileSystemManager.IsReparsePoint(gameState))
            return (null, null);
        var name = Path.GetFileName(path);
        string? alias = null;
        foreach (var directory in Directory.EnumerateDirectories(gameState, "*", SearchOption.TopDirectoryOnly))
        {
            if (!Path.GetFileName(directory).Equals("player", StringComparison.OrdinalIgnoreCase) ||
                FileSystemManager.IsReparsePoint(directory)) continue;
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
            {
                if (!Path.GetFileName(file).Equals(name, StringComparison.OrdinalIgnoreCase) ||
                    FileSystemManager.IsReparsePoint(file)) continue;
                if (alias != null)
                    throw new InvalidDataException($"Canonical skill source '{path}' has ambiguous case aliases.");
                alias = FileSystemManager.GetLocalRelativePath(_fs.GameSessionPath, file, false);
            }
        }
        if (alias == null) return (null, null);
        result = await SkillClosureStreamProjection.ReadOrdinaryAsync(_fs, lease, alias, mastery);
        return (result ?? throw new InvalidDataException($"Canonical skill source alias disappeared: '{alias}'."), alias);
    }

    private static async Task<SkillArchiveAdmission> ValidateArchivedSkillMasteryAsync(
        IReadOnlyDictionary<string, ZipArchiveEntry> entries)
    {
        var active = await ReadSkillMemberAsync(ValidationService.CanonicalActiveSkillsPath, mastery: false);
        var mastery = await ReadSkillMemberAsync(ValidationService.CanonicalSkillMasteryPath, mastery: true);
        RequireCanonicalSkillMasteryClosure(active?.Json, mastery?.Json);
        return new(SkillIdentity(active), SkillIdentity(mastery));

        async Task<SkillClosureStreamProjection.Result?> ReadSkillMemberAsync(string path, bool mastery)
        {
            var entry = FindOriginalArchiveEntry(entries, path);
            if (entry == null) return null;
            await using var input = entry.Open();
            using var exact = new ZipEntryExactReadStream(input, entry.Length, entry.Crc32, $"Canonical state '{path}'");
            var result = SkillClosureStreamProjection.Read(exact, entry.Length, mastery);
            if (result.Sha256 != null) await exact.CompleteAsync(CancellationToken.None);
            return result;
        }
    }

    private static void RequireSkillArchivePayloads(SkillArchiveAdmission admission,
        List<SaveIntegrityManifestEntry> manifestEntries)
    {
        Require(ValidationService.CanonicalActiveSkillsPath, admission.Active, admission.ActiveSourcePath);
        Require(ValidationService.CanonicalSkillMasteryPath, admission.Mastery, admission.MasterySourcePath);
        void Require(string path, ArchiveMemberIdentity? original, string? sourcePath)
        {
            var matches = manifestEntries.Where(claim => claim.Path.Equals(path,
                StringComparison.OrdinalIgnoreCase)).ToArray();
            if (original == null ? matches.Length != 0 :
                sourcePath == null || matches.Length != 1 || !matches[0].Path.Equals(sourcePath,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
                matches[0].Length != original.Length ||
                !matches[0].Sha256.Equals(original.Sha256, StringComparison.Ordinal))
                throw new InvalidDataException($"Canonical skill admission has no matching original archive payload: '{path}'.");
        }
    }

    private static TrustedLocalFileImage? BindOriginalSkillStage(
        string path, ArchiveMemberIdentity? original, bool entryPresent,
        TrustedLocalFileScope scope, string stagingRoot)
    {
        var file = Path.Combine(stagingRoot, path.Replace('/', Path.DirectorySeparatorChar));
        if (original == null)
        {
            if (entryPresent || File.Exists(scope.ValidateFile(file)))
                throw new InvalidDataException($"Unexpected detached skill state: '{path}'.");
            return null;
        }
        if (!entryPresent)
            throw new InvalidDataException($"Prepared archive is missing canonical skill state: '{path}'.");
        var image = TrustedLocalFileImage.CaptureFile(scope, file);
        if (image.Length != original.Length || !string.Equals(image.Sha256, original.Sha256, StringComparison.Ordinal))
            throw new InvalidDataException($"Detached skill state differs from the validated original archive member: '{path}'.");
        return image;
    }

    private static void RequireCanonicalSkillMasteryClosure(string? activeJson, string? masteryJson)
    {
        var issues = ValidationService.ValidateCanonicalPlayerSkillMastery(activeJson, masteryJson);
        if (issues.Any(issue => issue.Severity == IssueSeverity.Error))
            throw new InvalidDataException("Canonical skill mastery admission failed: " +
                string.Join("; ", issues.Select(issue => $"{issue.Code}: {issue.FilePath}")));
    }
}
