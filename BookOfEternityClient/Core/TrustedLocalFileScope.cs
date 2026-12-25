using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace BookOfEternityClient.Core;

/// <summary>
/// Reports a non-following namespace kind and any regular-file ancestor that prevents reaching the name.
/// </summary>
/// <param name="Kind">
/// The observed kind, or Missing when a validated ancestor prevents access to the name.
/// </param>
/// <param name="BlockingFileAncestor">
/// The exact regular-file ancestor, or null when no regular file blocks the name.
/// </param>
internal readonly record struct TrustedLocalNamespaceObservation(
    TrustedLocalNamespaceKind Kind, string? BlockingFileAncestor);

/// <summary>
/// Constrains ordinary application file operations in a trusted local namespace.
/// Checks do not promise protection against a hostile concurrent computer owner.
/// </summary>
internal sealed class TrustedLocalFileScope
{
    internal readonly record struct OriginalReadIdentity(ulong Device, ulong Low, ulong High);
    // Exact spelling avoids broadening grants on case-sensitive Windows folders.
    private static readonly StringComparer PathComparer = StringComparer.Ordinal;
    private readonly string[] _roots;
    private readonly HashSet<string> _exactFiles;

    internal static bool IsDirectoryGrantTarget(string path, IEnumerable<string> roots, bool windows)
    {
        var candidate = windows ? NormalizeWindowsPathSpelling(path) : path;
        return roots.Any(root => string.Equals(
            candidate,
            windows ? NormalizeWindowsPathSpelling(root) : root,
            windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
    }

    internal static string NormalizeWindowsPathSpelling(string path)
    {
        var normalized = path.Replace('/', '\\');
        ValidateWindowsComponents(normalized);
        if (normalized.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return @"\\" + normalized[8..];
        if (!normalized.StartsWith(@"\\?\", StringComparison.Ordinal))
            return normalized;
        var ordinary = normalized[4..];
        if (ordinary.Length >= 3 && char.IsAsciiLetter(ordinary[0]) &&
            ordinary[1] == ':' && ordinary[2] == '\\')
            return ordinary;
        throw new InvalidDataException("Only drive and UNC Windows file namespaces are supported.");
    }

    internal static bool IsWithinDirectory(string path, string directory, char separator) =>
        path.Length > directory.Length + 1 &&
        path.StartsWith(directory, StringComparison.Ordinal) &&
        path[directory.Length] == separator;

    internal static void ValidateWindowsPathSpelling(string path) => _ = NormalizeWindowsPathSpelling(path);

    private static void ValidateWindowsComponents(string path)
    {
        if (path.StartsWith(@"\\.\", StringComparison.Ordinal))
            throw new InvalidDataException("Device namespaces are not local storage paths.");
        var extended = path.StartsWith(@"\\?\", StringComparison.Ordinal);
        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < parts.Length; index++)
        {
            var part = parts[index];
            if (extended && index == 0 && part == "?")
                continue;
            if (index == (extended ? 1 : 0) && part.Length == 2 &&
                char.IsAsciiLetter(part[0]) && part[1] == ':')
                continue;
            if (part.EndsWith('.') || part.EndsWith(' ') ||
                part.Any(value => value < ' ' || value is ':' or '*' or '?' or '"' or '<' or '>' or '|'))
                throw new InvalidDataException("Ambiguous Windows path spelling is not a local storage name.");

            var name = part.Split('.')[0].TrimEnd(' ');
            if (name.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CONIN$", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase) ||
                (name.Length == 4 && "123456789¹²³".Contains(name[3]) &&
                 (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                  name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))))
                throw new InvalidDataException("Windows device names are not local storage files.");
        }
    }

    /// <summary>
    /// Normalizes explicit grants and checks their ordinary directory ancestors for this construction.
    /// </summary>
    /// <param name="roots">
    /// Explicit directory roots; the sequence must not be <see langword="null"/>. Each root must have an existing
    /// safe parent, while the root itself may be absent.
    /// </param>
    /// <param name="exactFiles">
    /// Optional exact file names with existing safe parents. A <see langword="null"/> sequence adds no exact grants.
    /// </param>
    internal TrustedLocalFileScope(IEnumerable<string> roots, IEnumerable<string>? exactFiles = null)
        : this(roots, exactFiles, Probe)
    {
    }

    /// <summary>
    /// Constructs ordinary read grants through explicit directory DATA without retaining the context.
    /// </summary>
    /// <param name="root">
    /// The absolute session directory grant; required parents keep their original validation.
    /// </param>
    /// <param name="phase">
    /// Current bounded directory DATA, or <see langword="null"/> for original fresh classification.
    /// </param>
    /// <returns>
    /// An ordinary scope retaining only grants; each subsequent operation selects its own classifiers.
    /// </returns>
    internal static TrustedLocalFileScope CreateForOrdinaryRead(string root, IReadPathObservations? phase) =>
        new([root], null, phase?.Active is { } current ? current.ObserveTrusted : Probe);

    /// <summary>
    /// Checks construction grants through the current request's classifier without retaining it.
    /// </summary>
    /// <param name="roots">
    /// Non-null explicit directory grants with required parents and optionally absent roots.
    /// </param>
    /// <param name="exactFiles">
    /// Optional exact file grants; <see langword="null"/> adds none.
    /// </param>
    /// <param name="observeEntry">
    /// The request-local classifier; its errors propagate and neither it nor its observations are stored.
    /// </param>
    private TrustedLocalFileScope(IEnumerable<string> roots, IEnumerable<string>? exactFiles,
        Func<string, EntryKind> observeEntry)
    {
        using var operationTiming = FileSystemManager.MeasureCurrentOperation("TrustedScope.Construct");
        ArgumentNullException.ThrowIfNull(roots);
        _roots = roots.Select(Normalize).Distinct(PathComparer).ToArray();
        _exactFiles = new HashSet<string>((exactFiles ?? []).Select(Normalize), PathComparer);
        if (_roots.Length == 0 && _exactFiles.Count == 0)
            throw new ArgumentException("A local file scope requires an explicit root or file.");

        foreach (var root in _roots)
        {
            ValidateConstructionRoot(root, observeEntry);
        }
        foreach (var parent in _exactFiles.Select(file => Path.GetDirectoryName(file)!).Distinct(PathComparer))
            ValidateDirectories(parent, allowMissing: false, observeEntry);
    }

    /// <summary>
    /// Checks a root and its required file with one observation of each shared path in this request.
    /// </summary>
    /// <param name="root">
    /// The absolute directory grant with an existing ordinary parent; the root itself may be absent.
    /// </param>
    /// <param name="path">
    /// The absolute granted file name, which must be present and ordinary.
    /// </param>
    /// <param name="observeEntry">
    /// Optional request-local classifier for isolated fixtures; <see langword="null"/> uses real metadata.
    /// No classifier or observation survives this call, and classifier errors propagate unchanged.
    /// </param>
    internal static void ValidateRootAndRequiredFile(string root, string path,
        Func<string, EntryKind>? observeEntry = null)
    {
        var observeOnce = ObserveOnce(observeEntry ?? Probe);
        var scope = new TrustedLocalFileScope([root], null, observeOnce);
        scope.ValidateFile(path, allowMissing: false, observeOnce);
    }

    /// <summary>
    /// Checks a root and one namespace with request-local observations, returning only ordinary grants and DATA.
    /// </summary>
    /// <param name="root">
    /// The absolute directory grant with a required ordinary parent and optionally absent root.
    /// </param>
    /// <param name="path">
    /// The absolute granted namespace name to observe after construction checks.
    /// </param>
    /// <param name="observation">
    /// The observed ordinary kind and optional blocking file ancestor; this does not grant authority.
    /// </param>
    /// <param name="observeEntry">
    /// Optional invocation-local fixture classifier; <see langword="null"/> queries real metadata.
    /// Exceptions propagate without being cached; the returned scope retains no classifier or observations.
    /// </param>
    /// <param name="timingOwner">
    /// Optional manager whose existing phase receiver and synchronous contexts should be used.
    /// <see langword="null"/> leaves the current timing context unchanged.
    /// </param>
    /// <param name="constructionOperationName">
    /// Optional construction phase name for <paramref name="timingOwner"/>; <see langword="null"/> omits that phase timer.
    /// </param>
    /// <param name="observationOperationName">
    /// Optional namespace phase name for <paramref name="timingOwner"/>; <see langword="null"/> omits that phase timer.
    /// </param>
    /// <returns>
    /// An ordinary scope retaining only normalized grants. Every later operation performs its own fresh checks.
    /// </returns>
    internal static TrustedLocalFileScope CreateAndObserveNamespace(string root, string path,
        out TrustedLocalNamespaceObservation observation, Func<string, EntryKind>? observeEntry = null,
        FileSystemManager? timingOwner = null, string? constructionOperationName = null,
        string? observationOperationName = null)
    {
        var observeOnce = ObserveOnce(observeEntry ?? Probe);
        TrustedLocalFileScope scope;
        using (constructionOperationName is null ? null : timingOwner?.MeasureOperation(constructionOperationName))
        using (timingOwner?.EnterOperationTimingContext())
            scope = new TrustedLocalFileScope([root], null, observeOnce);
        using (observationOperationName is null ? null : timingOwner?.MeasureOperation(observationOperationName))
        using (timingOwner?.EnterOperationTimingContext())
            observation = scope.ObserveNamespace(path, observeOnce);
        return scope;
    }

    /// <summary>
    /// Shares completed classifications only within the caller's synchronous validation request.
    /// </summary>
    /// <param name="observeEntry">
    /// The real or isolated-fixture classifier; exceptions propagate and are never recorded as observations.
    /// </param>
    /// <returns>
    /// A local observer that must be discarded when the request returns or throws, before any later operation.
    /// </returns>
    private static Func<string, EntryKind> ObserveOnce(Func<string, EntryKind> observeEntry)
    {
        var observations = new Dictionary<string, EntryKind>(PathComparer);
        return path =>
        {
            if (observations.TryGetValue(path, out var kind)) return kind;
            kind = observeEntry(path);
            observations.Add(path, kind);
            return kind;
        };
    }

    /// <summary>
    /// Freshly checks one granted file's ancestors and ordinary or missing leaf without opening it.
    /// </summary>
    /// <param name="path">
    /// The absolute granted file name to normalize and inspect.
    /// </param>
    /// <param name="allowMissing">
    /// Whether an absent leaf is accepted. A required absent file throws <see cref="FileNotFoundException"/>.
    /// </param>
    /// <returns>
    /// The normalized granted name after all ancestor and leaf checks succeed.
    /// </returns>
    internal string ValidateFile(string path, bool allowMissing = true)
        => ValidateFile(path, allowMissing, Probe);

    /// <summary>
    /// Checks one file through the current request's classifier without storing observations on this scope.
    /// </summary>
    /// <param name="path">
    /// The absolute granted file name to normalize and inspect.
    /// </param>
    /// <param name="allowMissing">
    /// Whether an absent leaf is accepted instead of throwing <see cref="FileNotFoundException"/>.
    /// </param>
    /// <param name="observeEntry">
    /// The current request's non-null classifier, whose failures propagate unchanged.
    /// </param>
    /// <returns>
    /// The normalized admitted name, without opening the file or retaining authority for a later operation.
    /// </returns>
    internal string ValidateFile(string path, bool allowMissing, Func<string, EntryKind> observeEntry)
    {
        using var operationTiming = FileSystemManager.MeasureCurrentOperation("TrustedScope.ValidateFile");
        var normalized = Normalize(path);
        EnsureAllowed(normalized, file: true);
        ValidateDirectories(Path.GetDirectoryName(normalized)!, allowMissing: true, observeEntry);
        ValidateFileLeaf(normalized, allowMissing, observeEntry);
        return normalized;
    }

    // Fresh leaf identity is DATA for one original acquisition, never a grant.
    internal string ValidateFileWithIdentity(string path, out OriginalReadIdentity? identity,
        Func<string, EntryKind>? observeParent = null,
        Func<string, (EntryKind Kind, OriginalReadIdentity? Identity)>? observeLeaf = null)
    {
        using var operationTiming = FileSystemManager.MeasureCurrentOperation("TrustedScope.ValidateFile");
        var normalized = Normalize(path);
        EnsureAllowed(normalized, file: true);
        ValidateDirectories(Path.GetDirectoryName(normalized)!, allowMissing: true, observeParent ?? Probe);
        var leaf = observeLeaf == null ? ProbeWithIdentity(normalized) : observeLeaf(normalized);
        identity = leaf.Identity;
        ValidateFileLeafKind(normalized, allowMissing: true, leaf.Kind);
        return normalized;
    }

    // Not eligible for retained directory DATA: this must inspect the actual
    // named leaf of the current constructor attempt, even in a read batch.
    internal static (EntryKind Kind, OriginalReadIdentity? Identity) ProbeWithIdentity(string path)
    {
        var kind = ProbeCore(path, captureIdentity: true, out var identity);
        return (kind, identity);
    }

    internal static OriginalReadIdentity? ReadOpenedIdentity(SafeFileHandle handle)
    {
        if (OperatingSystem.IsWindows())
        {
            var identity = PhysicalFileAuthority.CaptureFileIdentity(handle, "original ordinary read");
            if (identity.IsDirectory) throw new InvalidDataException("The opened original is not a regular file.");
            return new(identity.VolumeSerialNumber, identity.FileIdLow, identity.FileIdHigh);
        }
        if (!OperatingSystem.IsLinux()) return null;
        const int atEmptyPath = 0x1000;
        if (Statx(handle.DangerousGetHandle().ToInt32(), "", atEmptyPath, 0x101, out var status) != 0)
            throw new IOException("Could not inspect the opened original identity.", new Win32Exception(Marshal.GetLastPInvokeError()));
        if ((status.Mask & 0x101) != 0x101 || (status.Mode & 0xF000) != 0x8000)
            throw new InvalidDataException("The opened original does not have an ordinary file identity.");
        return IdentityOf(status);
    }

    private static OriginalReadIdentity IdentityOf(LinuxFileStatus status) =>
        new(((ulong)status.DeviceMajor << 32) | status.DeviceMinor, status.Inode, 0);

    /// <summary>
    /// Admits a complete read-only file request with fresh parent checks shared only within this call.
    /// </summary>
    /// <param name="paths">
    /// Absolute file names to materialize, normalize and check against the existing grants before physical admission.
    /// The sequence must not be <see langword="null"/>; an empty sequence returns an empty result.
    /// </param>
    /// <param name="allowMissing">
    /// Whether absent leaves are accepted. Links, special entries and regular-file ancestors are always refused.
    /// </param>
    /// <returns>
    /// Normalized admitted names in request order, including duplicates. This call creates no files or directories;
    /// later operations must perform their own fresh validation.
    /// </returns>
    internal string[] ValidateFiles(IEnumerable<string> paths, bool allowMissing = true)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var normalized = paths.Select(Normalize).ToArray();
        foreach (var path in normalized) EnsureAllowed(path, file: true);
        foreach (var parent in normalized.Select(path => Path.GetDirectoryName(path)!).Distinct(PathComparer))
            ValidateDirectories(parent, allowMissing: true);
        foreach (var path in normalized) ValidateFileLeaf(path, allowMissing);
        return normalized;
    }

    /// <summary>
    /// Checks a normalized leaf after its grant and ancestors have been admitted by the current operation.
    /// </summary>
    /// <param name="normalized">
    /// The normalized granted file name with freshly validated ancestors.
    /// </param>
    /// <param name="allowMissing">
    /// Whether a missing leaf is accepted instead of throwing <see cref="FileNotFoundException"/>.
    /// </param>
    private static void ValidateFileLeaf(string normalized, bool allowMissing)
        => ValidateFileLeaf(normalized, allowMissing, Probe);

    /// <summary>
    /// Applies required-file and ordinary-kind rules to the current request's leaf observation.
    /// </summary>
    /// <param name="normalized">
    /// The normalized granted leaf with ancestors already checked by this request.
    /// </param>
    /// <param name="allowMissing">
    /// Whether an absent leaf is accepted instead of throwing <see cref="FileNotFoundException"/>.
    /// </param>
    /// <param name="observeEntry">
    /// The current request's classifier; its exceptions propagate unchanged.
    /// </param>
    private static void ValidateFileLeaf(string normalized, bool allowMissing, Func<string, EntryKind> observeEntry)
    {
        ValidateFileLeafKind(normalized, allowMissing, observeEntry(normalized));
    }

    private static void ValidateFileLeafKind(string normalized, bool allowMissing, EntryKind kind)
    {
        if (kind == EntryKind.Missing && !allowMissing)
            throw new FileNotFoundException("The required local file is absent.", normalized);
        if (kind is not (EntryKind.RegularFile or EntryKind.Missing))
            throw new InvalidDataException("The local file path is not a regular file: " + normalized);
    }

    internal string EnsureDirectory(string path)
    {
        var normalized = ValidateDirectory(path);
        Directory.CreateDirectory(normalized);
        ValidateDirectories(normalized, allowMissing: false);
        return normalized;
    }

    internal void DeleteOwnedFile(string path) => File.Delete(ValidateFile(path));

    internal void DeleteOwnedTree(string path)
    {
        var normalized = ValidateDirectory(path);
        if (Probe(normalized) == EntryKind.Missing)
            return;

        // Preflight the complete owned tree before deleting any evidence. Neither
        // enumeration nor removal follows a link to a different namespace.
        var directories = new List<string> { normalized };
        var files = new List<string>();
        for (var index = 0; index < directories.Count; index++)
        {
            var directory = ValidateDirectory(directories[index], allowMissing: false);
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                // Reject ambiguous literal names before Windows normalizes a
                // trailing dot/space into a different sibling during probing.
                var literalEntry = Normalize(entry);
                if (Probe(literalEntry) == EntryKind.Directory)
                    directories.Add(ValidateDirectory(literalEntry, allowMissing: false));
                else
                    files.Add(ValidateFile(literalEntry, allowMissing: false));
            }
        }

        foreach (var file in files)
            DeleteOwnedFile(file);
        for (var index = directories.Count - 1; index >= 0; index--)
            Directory.Delete(ValidateDirectory(directories[index], allowMissing: false), recursive: false);
    }

    /// <summary>
    /// Freshly validates one granted directory and its ancestors.
    /// </summary>
    /// <param name="path">
    /// Fully qualified directory name admitted by this scope.
    /// </param>
    /// <param name="allowMissing">
    /// Whether an absent directory terminates the chain successfully.
    /// </param>
    /// <returns>
    /// The normalized admitted name.
    /// </returns>
    internal string ValidateDirectory(string path, bool allowMissing = true) => ValidateDirectory(path, allowMissing, Probe);

    /// <summary>
    /// Validates a directory through the current synchronous request's classifier.
    /// </summary>
    /// <param name="path">
    /// Fully qualified directory name to validate against the existing grants.
    /// </param>
    /// <param name="allowMissing">
    /// Whether an absent directory terminates the chain successfully.
    /// </param>
    /// <param name="observeEntry">
    /// Request-local classifier which is neither stored nor returned by this scope.
    /// </param>
    /// <returns>
    /// The normalized name after the original grant and kind checks.
    /// </returns>
    internal string ValidateDirectory(string path, bool allowMissing, Func<string, EntryKind> observeEntry)
    {
        var normalized = Normalize(path);
        EnsureAllowed(normalized, file: false);
        ValidateDirectories(normalized, allowMissing, observeEntry);
        return normalized;
    }

    /// <summary>
    /// Validates spelling and the explicit grant without assuming the current name is a file or directory.
    /// </summary>
    /// <param name="path">
    /// The fully qualified namespace name; traversal and ambiguous native spellings are refused.
    /// </param>
    /// <returns>
    /// The normalized granted name, without granting permission to follow a link or mutate a scope root.
    /// </returns>
    internal string ValidateNamespacePath(string path)
    {
        var normalized = Normalize(path);
        EnsureAllowed(normalized, file: !_roots.Contains(normalized, PathComparer));
        return normalized;
    }

    /// <summary>
    /// Walks ancestors before probing the name, refusing links and special entries without following them.
    /// </summary>
    /// <param name="path">
    /// The granted namespace name to observe. A file blocker is reported rather than treated as authority for absence.
    /// </param>
    /// <returns>
    /// The ordinary kind and optional file blocker; the caller must match any blocker against admitted evidence.
    /// </returns>
    internal TrustedLocalNamespaceObservation ObserveNamespace(string path)
        => ObserveNamespace(path, Probe);

    /// <summary>
    /// Observes one namespace through the current request's classifier while retaining blocker semantics.
    /// </summary>
    /// <param name="path">
    /// The absolute granted namespace name to normalize and inspect.
    /// </param>
    /// <param name="observeEntry">
    /// The current request's non-null classifier, whose failures propagate unchanged.
    /// </param>
    /// <returns>
    /// The ordinary kind and optional blocking regular-file ancestor, without mutation or retained authority.
    /// </returns>
    private TrustedLocalNamespaceObservation ObserveNamespace(string path, Func<string, EntryKind> observeEntry)
    {
        using var operationTiming = FileSystemManager.MeasureCurrentOperation("TrustedScope.ObserveNamespace");
        var normalized = ValidateNamespacePath(path);
        var ancestors = new Stack<string>();
        for (var ancestor = Path.GetDirectoryName(normalized); ancestor != null; ancestor = Path.GetDirectoryName(ancestor))
            ancestors.Push(ancestor);
        foreach (var ancestor in ancestors)
        {
            var kind = observeEntry(ancestor);
            if (kind == EntryKind.Missing) return new(TrustedLocalNamespaceKind.Missing, null);
            if (kind == EntryKind.RegularFile) return new(TrustedLocalNamespaceKind.Missing, ancestor);
            if (kind != EntryKind.Directory)
                throw new InvalidDataException("A namespace ancestor is linked or not an ordinary entry: " + ancestor);
        }
        return observeEntry(normalized) switch
        {
            EntryKind.Missing => new(TrustedLocalNamespaceKind.Missing, null),
            EntryKind.RegularFile => new(TrustedLocalNamespaceKind.File, null),
            EntryKind.Directory => new(TrustedLocalNamespaceKind.Directory, null),
            _ => throw new InvalidDataException("A namespace entry is linked or not ordinary: " + normalized)
        };
    }

    private void EnsureAllowed(string path, bool file)
    {
        var directoryGrant = _roots.Contains(path, PathComparer);
        if (file && IsDirectoryGrantTarget(path, _roots, OperatingSystem.IsWindows()))
            throw new InvalidDataException("A directory grant cannot be used as a file target.");
        if ((!file && directoryGrant) || (file && _exactFiles.Contains(path)) ||
            _roots.Any(root => IsWithinDirectory(path, root, Path.DirectorySeparatorChar)))
            return;
        throw new InvalidDataException("The path is outside the explicitly allowed local storage scope.");
    }

    private static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new InvalidDataException("A local storage path must be absolute.");
        if (path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]).Contains(".."))
            throw new InvalidDataException("Parent traversal is not a local storage path.");
        if (OperatingSystem.IsWindows())
            path = NormalizeWindowsPathSpelling(path);
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return normalized;
    }

    /// <summary>
    /// Validates one construction root with invocation-local observations and retains no callback or result.
    /// </summary>
    /// <param name="normalizedRoot">
    /// An already normalized absolute directory grant with a required parent and an optionally absent root.
    /// A filesystem root, <see langword="null"/> or empty value cannot provide the required parent and is refused.
    /// </param>
    /// <param name="observeEntry">
    /// The entry observer for this invocation. Production supplies the real classifier; a
    /// <see langword="null"/> callback is rejected, and observation exceptions propagate unchanged.
    /// </param>
    internal static void ValidateConstructionRoot(string normalizedRoot, Func<string, EntryKind> observeEntry)
    {
        ArgumentNullException.ThrowIfNull(observeEntry);
        var parent = Path.GetDirectoryName(normalizedRoot)
            ?? throw new InvalidDataException("A filesystem root is not a local storage scope.");
        ValidateDirectories(parent, allowMissing: false, observeEntry);
        var kind = observeEntry(normalizedRoot);
        if (kind is not (EntryKind.Directory or EntryKind.Missing))
            throw new InvalidDataException("A local storage ancestor is missing, linked or not a directory: " + normalizedRoot);
    }

    /// <summary>
    /// Freshly validates the requested directory chain through the ordinary physical classifier.
    /// </summary>
    /// <param name="path">
    /// The normalized absolute directory name whose chain is checked from the volume root.
    /// </param>
    /// <param name="allowMissing">
    /// Whether the first absent directory ends validation successfully; other non-directory kinds always refuse.
    /// </param>
    private static void ValidateDirectories(string path, bool allowMissing) =>
        ValidateDirectories(path, allowMissing, Probe);

    /// <summary>
    /// Validates one complete directory chain with the current invocation's entry observations.
    /// </summary>
    /// <param name="path">
    /// The normalized absolute directory name whose chain is checked from the volume root.
    /// </param>
    /// <param name="allowMissing">
    /// Whether the first absent directory ends validation successfully; required absence throws.
    /// </param>
    /// <param name="observeEntry">
    /// The non-null invocation-local observer; its errors propagate and no observations are retained afterward.
    /// </param>
    private static void ValidateDirectories(string path, bool allowMissing, Func<string, EntryKind> observeEntry)
    {
        using var operationTiming = FileSystemManager.MeasureCurrentOperation("TrustedScope.ValidateDirectories");
        var ancestors = new Stack<string>();
        for (string? current = path; current != null; current = Path.GetDirectoryName(current))
            ancestors.Push(current);
        foreach (var directory in ancestors)
        {
            var kind = observeEntry(directory);
            if (kind == EntryKind.Missing && allowMissing)
                return;
            if (kind != EntryKind.Directory)
                throw new InvalidDataException("A local storage ancestor is missing, linked or not a directory: " + directory);
        }
    }

    /// <summary>
    /// Describes a non-following namespace observation without granting access or mutation authority.
    /// </summary>
    internal enum EntryKind
    {
        /// <summary>
        /// No entry is present at the observed name.
        /// </summary>
        Missing,
        /// <summary>
        /// The observed entry is an ordinary regular file.
        /// </summary>
        RegularFile,
        /// <summary>
        /// The observed entry is an ordinary directory.
        /// </summary>
        Directory,
        /// <summary>
        /// The observed entry is a symbolic link or another reparse point.
        /// </summary>
        Link,
        /// <summary>
        /// The observed entry has a special or unsupported type.
        /// </summary>
        Other
    }

    /// <summary>
    /// Classifies one entry through the original metadata query and platform-specific type checks.
    /// </summary>
    /// <param name="path">
    /// The exact name passed to the existing non-following classifier.
    /// </param>
    /// <returns>
    /// The observed entry kind, including missing for the original missing-file exceptions; other failures retain their original propagation.
    /// </returns>
    internal static EntryKind Probe(string path) => ProbeCore(path, false, out _);

    private static EntryKind ProbeCore(string path, bool captureIdentity, out OriginalReadIdentity? identity)
    {
        identity = null;
        FileAttributes attributes;
        try
        {
            using var operationTiming = FileSystemManager.MeasureCurrentOperation("TrustedScope.Probe.GetAttributes");
            attributes = File.GetAttributes(path);
        }
        catch (FileNotFoundException) { return EntryKind.Missing; }
        catch (DirectoryNotFoundException) { return EntryKind.Missing; }
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            return EntryKind.Link;
        if ((attributes & FileAttributes.Directory) != 0)
            return EntryKind.Directory;
        if ((attributes & FileAttributes.Device) != 0)
            return EntryKind.Other;
        if (!OperatingSystem.IsLinux())
        {
            if (captureIdentity && OperatingSystem.IsWindows())
            {
                var metadata = PhysicalFileAuthority.ObserveOrdinaryReadIdentity(path);
                if (metadata == null) return EntryKind.Missing;
                identity = new(metadata.VolumeSerialNumber, metadata.FileIdLow, metadata.FileIdHigh);
            }
            return EntryKind.RegularFile;
        }

        // .NET 8 Unix FileAttributes maps FIFOs/sockets/devices to Normal. Query
        // only the stable Linux file-type ABI, without opening a potentially
        // blocking special file or inventing physical identity authority.
        const int atCurrentDirectory = -100;
        const int noFollow = 0x100;
        const int noAutomount = 0x800;
        const uint typeMask = 1;
        var mask = captureIdentity ? typeMask | 0x100u : typeMask;
        if (Statx(atCurrentDirectory, path, noFollow | noAutomount, mask, out var status) != 0)
        {
            var error = Marshal.GetLastPInvokeError();
            if (error == 2) return EntryKind.Missing;
            throw new IOException("Could not inspect the local file type: " + path, new Win32Exception(error));
        }
        if ((status.Mask & mask) != mask)
            throw new IOException("The filesystem did not report the requested local file metadata.");
        if (captureIdentity && (status.Mode & 0xF000) == 0x8000)
            identity = IdentityOf(status);
        return (status.Mode & 0xF000) switch
        {
            0x8000 => EntryKind.RegularFile,
            0x4000 => EntryKind.Directory,
            0xA000 => EntryKind.Link,
            _ => EntryKind.Other
        };
    }

    // Linux statx has a fixed 256-byte ABI. Identity fields are used only on explicit original-read admission.
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxFileStatus
    {
        [FieldOffset(0)] internal uint Mask;
        [FieldOffset(28)] internal ushort Mode;
        [FieldOffset(32)] internal ulong Inode;
        [FieldOffset(136)] internal uint DeviceMajor;
        [FieldOffset(140)] internal uint DeviceMinor;
    }

    [DllImport("libc", EntryPoint = "statx", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern int Statx(int directory, string path, int flags, uint mask, out LinuxFileStatus status);
}
