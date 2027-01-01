using System.Globalization;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

// Raw byte identity is DATA only; callers join it to the originating
// archive/canonical lease and do not retain domain authority across that
// boundary. Invalid input cannot yield a usable fingerprint.
internal sealed record ResourceHistoryStreamAdmission(
    ResourceHistoryStateResult Result,
    long Length,
    string? Sha256);

internal sealed partial class ResourceHistoryState
{
    /// <summary>
    /// Reads complete actual rows and applies the same typed parser,
    /// global validators, replay/identity indexes and semantic fingerprint.
    /// Removed representations are the whole original string and DOM,
    /// not any necessary history rows or global semantic checks.
    /// </summary>
    internal static ResourceHistoryStreamAdmission ParseCanonicalStream(
        Stream source, long length, ResourceDefinitionCatalog definitions,
        ResourceAuthorityWorkMeter? workMeter = null)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        try
        {
            using var reader = new CanonicalArchiveJsonReader(source, length);
            if (!reader.ReadToken(out var first, out _))
                return new(Failure("resource_history_invalid_root", "non-empty strict JSON object",
                    "empty or whitespace-only file"), length, null);
            if (first != JsonTokenType.StartObject)
                return new(Failure("resource_history_invalid_root", "strict JSON object", first.ToString()),
                    length, null);

            const string rootPath = ResourceMaterializationContract.HistoryPath;
            var issues = new List<ValidationIssue>();
            var parsed = new List<ResourceTransition>();
            var fields = new HashSet<string>(StringComparer.Ordinal);
            bool schemaValid = false, entriesValid = false;
            string schemaActual = "missing", entriesActual = "missing";
            while (true)
            {
                var token = reader.ReadRequired(out var field);
                if (token == JsonTokenType.EndObject) break;
                if (token != JsonTokenType.PropertyName || field is null)
                    throw new JsonException("Resource history root is not a property envelope.");
                var path = rootPath + "." + field;
                if (!fields.Add(field))
                    Add(issues, path, "resource_history_duplicate_property",
                        "one occurrence of each exact property", field);
                if (!RootFields.Contains(field))
                    Add(issues, path, "resource_history_unknown_field",
                        "registered current-schema field", field);
                if (field == "entries" && reader.PeekRequired() == JsonTokenType.StartArray)
                {
                    reader.ReadRequired(out _);
                    entriesValid = true;
                    int index = 0;
                    while (reader.ReadArrayElement() is { } row)
                    {
                        using (row)
                        {
                            var rowPath = $"{rootPath}.entries[{index++}]";
                            var value = row.RootElement;
                            workMeter?.VisitInitialHistoryInput();
                            ResourceMaterializationContract.FindDuplicateProperties(value,
                                rowPath, issues, "resource_history_duplicate_property");
                            var transition = ParseTransition(value, rowPath, definitions, issues);
                            if (transition != null) parsed.Add(transition);
                        }
                    }
                    continue;
                }
                using var propertyValue = reader.ReadPropertyValue();
                var element = propertyValue.RootElement;
                ResourceMaterializationContract.FindDuplicateProperties(element, path, issues,
                    "resource_history_duplicate_property");
                if (field == "schemaVersion")
                {
                    schemaValid = element.ValueKind == JsonValueKind.Number &&
                        element.TryGetInt32(out var version) &&
                        version == ResourceMaterializationContract.SchemaVersion;
                    if (!schemaValid) schemaActual = element.GetRawText();
                }
                else if (field == "entries")
                {
                    entriesValid = false;
                    entriesActual = element.GetRawText();
                }
            }
            if (reader.ReadToken(out _, out _)) throw new JsonException("Resource history contains trailing JSON.");
            if (!schemaValid)
                Add(issues, rootPath + ".schemaVersion", "resource_history_invalid_field",
                    ResourceMaterializationContract.SchemaVersion.ToString(CultureInfo.InvariantCulture), schemaActual);
            if (!entriesValid)
            {
                Add(issues, rootPath + ".entries", "resource_history_invalid_field",
                    "untruncated transition array", entriesActual);
                return new(new ResourceHistoryStateResult(null, issues.ToArray()), length, null);
            }
            ValidateTransitions(parsed, definitions, issues, workMeter);
            if (issues.Count != 0)
                return new(new ResourceHistoryStateResult(null, issues.ToArray()), length, null);
            return new(new ResourceHistoryStateResult(new ResourceHistoryState(parsed, workMeter), issues),
                length, reader.CompletedSha256());
        }
        catch (Exception failure) when (failure is JsonException or DecoderFallbackException)
        {
            return new(Failure("resource_history_invalid_json", "well-formed strict JSON object",
                failure.GetType().Name), length, null);
        }
    }

    /// <summary>
    /// Read current canonical history with participating-writer ownership
    /// and complete only a fully admitted stream. The caller supplies the
    /// same definitions catalog used for the related state and projection.
    /// </summary>
    internal static async Task<ResourceHistoryStreamAdmission> ReadOrdinaryStreamAsync(
        FileSystemManager files, FileSystemManager.CanonicalWriteLease lease,
        ResourceDefinitionCatalog definitions)
    {
        var source = await files.OpenOrdinaryReadFileAsync(lease, ResourceMaterializationContract.HistoryPath,
            retryTransientOpen: true, waitForExactSharing: true);
        if (source == null)
            return new(Failure("resource_history_root_missing",
                "present canonical resource history root", "missing", isMissing: true), 0, null);
        await using (source)
        {
            try
            {
                var result = ParseCanonicalStream(source.Stream, source.Length, definitions);
                if (result.Result.IsValid) source.Complete();
                else source.Abandon();
                return result;
            }
            catch
            {
                source.Abandon();
                throw;
            }
        }
    }
}
