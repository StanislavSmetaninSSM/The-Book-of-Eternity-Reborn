using System.Globalization;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

// Complete source-owned framing and typed root prerequisites, shared by the
// definition and state readers. Row collectors own the existing domain
// semantics; this mechanism never creates authority or persists a projection.
internal sealed record CanonicalResourceArrayRead<TRows>(
    TRows? Rows, bool CanUseRows, IReadOnlyList<ValidationIssue> Issues,
    long Length, string? Sha256) where TRows : class;

internal sealed record CanonicalResourceRootAdmission<TResult>(TResult Result, long Length, string? Sha256);

internal static class CanonicalResourceArrayStream
{
    // Only a fully admitted original can complete the ordinary read lease.
    // Result is typed operation DATA, not independent ownership authority.
    internal static async Task<CanonicalResourceRootAdmission<TResult>> ReadOrdinaryAsync<TResult>(
        FileSystemManager files, FileSystemManager.CanonicalWriteLease lease, string path,
        Func<Stream, long, CanonicalResourceRootAdmission<TResult>> parse,
        Func<CanonicalResourceRootAdmission<TResult>> missing)
    {
        var source = await files.OpenOrdinaryReadFileAsync(lease, path,
            retryTransientOpen: true, waitForExactSharing: true);
        if (source == null) return missing();
        await using (source)
        {
            try
            {
                var result = parse(source.Stream, source.Length);
                if (result.Sha256 != null) source.Complete();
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

    internal static CanonicalResourceArrayRead<TRows> Read<TRows>(
        Stream source, long length, string rootPath, string arrayField,
        string diagnosticPrefix, int domainLimit, string domainCountDescription,
        Func<TRows> createRows, Action<TRows, JsonElement, int> observeRow)
        where TRows : class
    {
        try
        {
            using var reader = new CanonicalArchiveJsonReader(source, length, $"Canonical resource root '{rootPath}'");
            if (!reader.ReadToken(out var first, out _))
                return Failure("invalid_root", "non-empty strict JSON object", "empty or whitespace-only file");
            if (first != JsonTokenType.StartObject)
            {
                // The original full-document parser distinguishes a valid
                // wrong shape from malformed JSON/trailing source.
                reader.SkipRemainingValue(first);
                if (reader.ReadToken(out _, out _)) throw new JsonException("Canonical resource root contains trailing JSON.");
                return Failure("invalid_root", "strict JSON object", first == JsonTokenType.StartArray ? "Array" : first.ToString());
            }
            var duplicateIssues = new List<ValidationIssue>();
            var unknownIssues = new List<ValidationIssue>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            TRows? rows = null;
            bool schemaValid = false, arrayValid = false;
            string schemaActual = "missing", arrayActual = "missing";
            long count = 0;
            while (true)
            {
                var token = reader.ReadRequired(out var field);
                if (token == JsonTokenType.EndObject) break;
                if (token != JsonTokenType.PropertyName || field is null)
                    throw new JsonException("Canonical resource root is not a property envelope.");
                var path = rootPath + "." + field;
                if (!seen.Add(field))
                    ResourceMaterializationContract.AddIssue(duplicateIssues, path,
                        diagnosticPrefix + "_duplicate_property", "one occurrence of each exact property", field);
                if (!field.Equals("schemaVersion", StringComparison.Ordinal) &&
                    !field.Equals(arrayField, StringComparison.Ordinal))
                    ResourceMaterializationContract.AddIssue(unknownIssues, path,
                        diagnosticPrefix + "_unknown_field", "registered current-schema field", field);

                if (field.Equals(arrayField, StringComparison.Ordinal) &&
                    reader.PeekRequired() == JsonTokenType.StartArray)
                {
                    reader.ReadRequired(out _);
                    arrayValid = true;
                    count = 0;
                    rows = createRows();
                    while (reader.ReadArrayElement() is { } row)
                    {
                        using (row)
                        {
                            var element = row.RootElement;
                            var rowPath = $"{path}[{count}]";
                            ResourceMaterializationContract.FindDuplicateProperties(element, rowPath,
                                duplicateIssues, diagnosticPrefix + "_duplicate_property");
                            if (count < domainLimit)
                                observeRow(rows, element, checked((int)count));
                            count++;
                        }
                    }
                    continue;
                }
                using var propertyValue = reader.ReadPropertyValue();
                var value = propertyValue.RootElement;
                ResourceMaterializationContract.FindDuplicateProperties(value, path,
                    duplicateIssues, diagnosticPrefix + "_duplicate_property");
                if (field.Equals("schemaVersion", StringComparison.Ordinal))
                {
                    schemaValid = value.ValueKind == JsonValueKind.Number &&
                        value.TryGetInt32(out var version) && version == ResourceMaterializationContract.SchemaVersion;
                    schemaActual = schemaValid ? "" : value.GetRawText();
                }
                else if (field.Equals(arrayField, StringComparison.Ordinal))
                {
                    arrayValid = false;
                    rows = null;
                    count = 0;
                    arrayActual = value.GetRawText();
                }
            }
            if (reader.ReadToken(out _, out _)) throw new JsonException("Canonical resource root contains trailing JSON.");

            // Match existing FindDuplicateProperties -> ValidateClosedObject
            // -> schemaVersion -> array shape/count ordering. Definitions
            // will reject all root issues before exposing typed row results;
            // state retains the existing typed errors on valid array shape.
            var issues = duplicateIssues;
            issues.AddRange(unknownIssues);
            if (!schemaValid)
                ResourceMaterializationContract.AddIssue(issues, rootPath + ".schemaVersion",
                    diagnosticPrefix + "_invalid_field",
                    ResourceMaterializationContract.SchemaVersion.ToString(CultureInfo.InvariantCulture), schemaActual);
            if (!arrayValid)
                ResourceMaterializationContract.AddIssue(issues, rootPath + "." + arrayField,
                    diagnosticPrefix + "_invalid_field", "array", arrayActual);
            else if (count > domainLimit)
                ResourceMaterializationContract.AddIssue(issues, rootPath + "." + arrayField,
                    diagnosticPrefix + "_limit_exceeded", $"at most {domainLimit} {domainCountDescription}",
                    count.ToString(CultureInfo.InvariantCulture));
            return new(rows, arrayValid && count <= domainLimit, issues, length,
                issues.Count == 0 ? reader.CompletedSha256() : null);
        }
        catch (JsonException failure)
        {
            return Failure("invalid_json", "well-formed strict JSON object", failure.GetType().Name);
        }
        catch (DecoderFallbackException failure)
        {
            throw new InvalidDataException($"Canonical resource state '{rootPath}' is not valid UTF-8.", failure);
        }

        CanonicalResourceArrayRead<TRows> Failure(string suffix, string expected, string actual)
        {
            var issues = new List<ValidationIssue>();
            ResourceMaterializationContract.AddIssue(issues, rootPath, diagnosticPrefix + "_" + suffix, expected, actual);
            return new(null, false, issues, length, null);
        }
    }
}
