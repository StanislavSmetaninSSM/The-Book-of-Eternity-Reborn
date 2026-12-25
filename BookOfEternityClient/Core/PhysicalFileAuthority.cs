using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace BookOfEternityClient.Core;

/// <summary>
/// Validates filesystem namespace entries and manages physical file and directory authorities.
/// </summary>
internal static partial class PhysicalFileAuthority
{
    private const uint DeleteAccess = 0x00010000;
    private const uint SynchronizeAccess = 0x00100000;
    private const uint FileListDirectory = 0x00000001;
    private const uint FileReadAttributes = 0x00000080;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint FileShareDelete = 0x00000004;
    private const uint CreateNew = 1;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x00000080;
    private const uint FileFlagWriteThrough = 0x80000000;
    private const uint FileFlagOverlapped = 0x40000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const int FileRenameInfo = 3;
    private const int NtFileRenameInformation = 10;
    private const int FileDispositionInfo = 4;
    private const int FileStandardInfoClass = 1;
    private const int FileIdInfoClass = 18;
    private const int FileAttributeTagInfo = 9;
    private const uint FileNameOpened = 0x00000008;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const int ErrorAccessDenied = 5;

    internal sealed class StableDirectory : IDisposable
    {
        private SafeFileHandle? _handle;

        internal StableDirectory(string fullPath, SafeFileHandle? handle)
        {
            FullPath = Path.GetFullPath(fullPath);
            _handle = handle;
        }

        internal string FullPath { get; private set; }
        internal SafeFileHandle? Handle => _handle;

        internal void RebindFullPathAfterRename(
            string expectedPath,
            string authorityName)
        {
            var normalizedPath = Path.GetFullPath(expectedPath);
            if (OperatingSystem.IsWindows())
            {
                var handle = _handle ??
                    throw new ObjectDisposedException(nameof(StableDirectory));
                EnsureHandlePathMatchesExpectedPath(
                    handle,
                    normalizedPath,
                    authorityName);
            }

            FullPath = normalizedPath;
        }

        public void Dispose()
        {
            var handle = _handle;
            _handle = null;
            handle?.Dispose();
        }
    }

    internal sealed record FileIdentity(
        ulong VolumeSerialNumber,
        ulong FileIdLow,
        ulong FileIdHigh,
        bool IsDirectory,
        uint NumberOfLinks);

    internal sealed record OpenedFileAuthority(
        FileIdentity Identity,
        string Sha256,
        long Length);

    internal enum NamespaceEntryKind
    {
        Missing,
        RegularFile,
        Directory,
        ReparsePoint
    }

    /// <summary>
    /// Classifies a direct child using a fresh non-following metadata handle on Windows.
    /// </summary>
    /// <param name="parent">
    /// Existing stable authority for the entry's direct parent.
    /// </param>
    /// <param name="expectedPath">
    /// Absolute child path whose final component is not followed.
    /// </param>
    /// <param name="authorityName">
    /// Description included in authority failures.
    /// </param>
    /// <param name="hooks">
    /// Optional scoped observer of actual Windows native open attempts.
    /// </param>
    /// <returns>
    /// The fresh observed entry kind, including Missing for native errors 2 or 3.
    /// </returns>
    internal static NamespaceEntryKind ProbeNamespaceEntry(
        StableDirectory parent,
        string expectedPath,
        string authorityName,
        PhysicalNamespaceProbeHooks? hooks = null)
    {
        EnsureDirectChild(parent, expectedPath, authorityName);
        var normalizedPath = Path.GetFullPath(expectedPath);
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                var attributes = File.GetAttributes(normalizedPath);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    return NamespaceEntryKind.ReparsePoint;
                return (attributes & FileAttributes.Directory) != 0
                    ? NamespaceEntryKind.Directory
                    : NamespaceEntryKind.RegularFile;
            }
            catch (FileNotFoundException)
            {
                return NamespaceEntryKind.Missing;
            }
            catch (DirectoryNotFoundException)
            {
                return NamespaceEntryKind.Missing;
            }
        }

        var access = FileReadAttributes | SynchronizeAccess;
        var share = FileShareRead | FileShareWrite;
        var flags = FileFlagOpenReparsePoint | FileFlagBackupSemantics;
        ObserveNamespaceNativeOpen(hooks, normalizedPath, access, share, flags,
            PhysicalNamespaceOpenKind.NamespaceEntry);
        SafeFileHandle handle;
        using (FileSystemManager.MeasureCurrentOperation("WindowsNative.CreateFileW.NamespaceEntry"))
        {
            handle = CreateFile(
                ToWindowsExtendedPath(normalizedPath),
                access,
                share,
                IntPtr.Zero,
                OpenExisting,
                flags,
                IntPtr.Zero);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                handle.Dispose();
                if (error is ErrorFileNotFound or ErrorPathNotFound)
                    return NamespaceEntryKind.Missing;
                throw CreateIoException(
                    $"Could not inspect {authorityName} namespace entry.",
                    error);
            }
        }

        using (handle)
        {
            EnsureHandleMatchesExpectedPath(
                handle,
                normalizedPath,
                authorityName,
                FileNameOpened);
            var attributeTag = GetAttributeTag(handle, authorityName);
            if ((attributeTag.FileAttributes & FileAttributes.ReparsePoint) != 0)
                return NamespaceEntryKind.ReparsePoint;
            return (attributeTag.FileAttributes & FileAttributes.Directory) != 0
                ? NamespaceEntryKind.Directory
                : NamespaceEntryKind.RegularFile;
        }
    }

    /// <summary>
    /// Classifies one fresh namespace entry through the original physical traversal.
    /// </summary>
    /// <param name="rootPath">
    /// Root path resolved to an absolute physical anchor; it may be missing, and the target must be a strict descendant.
    /// </param>
    /// <param name="expectedPath">
    /// Target path resolved to an absolute entry whose final component is not followed.
    /// </param>
    /// <param name="authorityName">
    /// Description included in existing authority refusals.
    /// </param>
    /// <param name="hooks">
    /// Optional per-invocation observations and controlled test boundaries; <see langword="null"/> preserves ordinary operation.
    /// </param>
    /// <returns>
    /// The observed final entry kind, or Missing after a missing validated ancestor.
    /// Invalid ancestors and authority failures retain their exceptions.
    /// </returns>
    internal static NamespaceEntryKind ProbeNamespaceEntryFromRoot(
        string rootPath,
        string expectedPath,
        string authorityName,
        PhysicalNamespaceProbeHooks? hooks = null) =>
        ProbeNamespaceEntryFromRootCore(rootPath, expectedPath, authorityName, hooks, combineDirectoryOpens: false);

    internal static StableDirectory EnsureStableDirectory(
        string rootPath,
        string targetPath,
        string authorityName)
    {
        var root = Path.GetFullPath(rootPath).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        var target = Path.GetFullPath(targetPath).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        if (!IsSameOrDescendant(target, root))
        {
            throw new InvalidDataException(
                $"{authorityName} directory is outside its physical root.");
        }

        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException(
                $"{authorityName} physical root does not exist: {root}");

        var current = OpenStableDirectory(root, authorityName);
        if (PathsEqual(root, target))
            return current;

        try
        {
            var relative = Path.GetRelativePath(root, target);
            foreach (var segment in relative.Split(
                         [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                         StringSplitOptions.RemoveEmptyEntries))
            {
                if (segment is "." or "..")
                {
                    throw new InvalidDataException(
                        $"{authorityName} directory traversal is forbidden.");
                }

                var childPath = Path.Combine(current.FullPath, segment);
                Directory.CreateDirectory(childPath);
                var child = OpenStableDirectory(childPath, authorityName);
                current.Dispose();
                current = child;
            }

            return current;
        }
        catch
        {
            current.Dispose();
            throw;
        }
    }

    internal static StableDirectory EnsureStableDirectory(
        StableDirectory rootAuthority,
        string targetPath,
        string authorityName)
    {
        ArgumentNullException.ThrowIfNull(rootAuthority);
        var root = rootAuthority.FullPath.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        var target = Path.GetFullPath(targetPath).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        if (!IsSameOrDescendant(target, root))
        {
            throw new InvalidDataException(
                $"{authorityName} directory is outside its retained physical root.");
        }

        var current = ReopenRetainedDirectory(
            rootAuthority,
            authorityName);
        if (PathsEqual(root, target))
            return current;

        try
        {
            var relative = Path.GetRelativePath(root, target);
            foreach (var segment in relative.Split(
                         [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                         StringSplitOptions.RemoveEmptyEntries))
            {
                if (segment is "." or "..")
                {
                    throw new InvalidDataException(
                        $"{authorityName} directory traversal is forbidden.");
                }

                var childPath = Path.Combine(
                    current.FullPath,
                    segment);
                Directory.CreateDirectory(childPath);
                var child = OpenStableDirectory(
                    childPath,
                    authorityName);
                current.Dispose();
                current = child;
            }

            return current;
        }
        catch
        {
            current.Dispose();
            throw;
        }
    }

    internal static StableDirectory OpenExistingStableDirectory(
        StableDirectory rootAuthority,
        string targetPath,
        string authorityName)
    {
        ArgumentNullException.ThrowIfNull(rootAuthority);
        var root = rootAuthority.FullPath.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        var target = Path.GetFullPath(targetPath).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        if (!IsSameOrDescendant(target, root))
        {
            throw new InvalidDataException(
                $"{authorityName} directory is outside its retained physical root.");
        }

        var current = ReopenRetainedDirectory(
            rootAuthority,
            authorityName);
        if (PathsEqual(root, target))
            return current;

        try
        {
            var relative = Path.GetRelativePath(root, target);
            foreach (var segment in relative.Split(
                         [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                         StringSplitOptions.RemoveEmptyEntries))
            {
                if (segment is "." or "..")
                {
                    throw new InvalidDataException(
                        $"{authorityName} directory traversal is forbidden.");
                }

                var child = OpenStableDirectory(
                    Path.Combine(
                        current.FullPath,
                        segment),
                    authorityName);
                current.Dispose();
                current = child;
            }

            return current;
        }
        catch
        {
            current.Dispose();
            throw;
        }
    }

    internal static StableDirectory CreateStableChildDirectory(
        StableDirectory parent,
        string expectedPath,
        string authorityName,
        bool requireNew)
    {
        ArgumentNullException.ThrowIfNull(parent);
        EnsureDirectChild(parent, expectedPath, authorityName);
        var normalizedPath = Path.GetFullPath(expectedPath);
        var existing = ProbeNamespaceEntry(
            parent,
            normalizedPath,
            authorityName);
        if (existing != NamespaceEntryKind.Missing)
        {
            if (!requireNew &&
                existing == NamespaceEntryKind.Directory)
            {
                return OpenStableDirectory(
                    normalizedPath,
                    authorityName);
            }

            throw new InvalidDataException(
                $"{authorityName} directory already exists or has the wrong kind.");
        }

        if (requireNew &&
            OperatingSystem.IsWindows())
        {
            if (!CreateDirectory(
                    ToWindowsExtendedPath(normalizedPath),
                    IntPtr.Zero))
            {
                throw CreateIoException(
                    $"Could not create {authorityName} directory.",
                    Marshal.GetLastWin32Error());
            }
        }
        else
        {
            Directory.CreateDirectory(normalizedPath);
        }

        return OpenStableDirectory(
            normalizedPath,
            authorityName);
    }

    /// <summary>
    /// Opens the existing directory authority and retains its configured rename exclusion.
    /// </summary>
    /// <param name="expectedPath">
    /// Existing absolute directory path.
    /// </param>
    /// <param name="authorityName">
    /// Description included in authority failures.
    /// </param>
    /// <param name="allowRename">
    /// Whether the returned authority also requests delete access for its caller's rename operations.
    /// </param>
    /// <param name="shareDelete">
    /// Whether other handles may request delete access; false retains ordinary rename exclusion.
    /// </param>
    /// <param name="hooks">
    /// Optional per-invocation native observations and a controlled validation boundary.
    /// </param>
    /// <returns>
    /// An owned directory authority that the caller must dispose.
    /// </returns>
    internal static StableDirectory OpenStableDirectory(
        string expectedPath,
        string authorityName,
        bool allowRename = false,
        bool shareDelete = false,
        PhysicalNamespaceProbeHooks? hooks = null)
    {
        var normalizedPath = Path.GetFullPath(expectedPath);
        if (!Directory.Exists(normalizedPath))
        {
            throw new DirectoryNotFoundException(
                $"{authorityName} directory does not exist: {normalizedPath}");
        }

        if (!OperatingSystem.IsWindows())
            return new StableDirectory(normalizedPath, handle: null);

        var access = FileListDirectory | SynchronizeAccess;
        if (allowRename)
            access |= DeleteAccess;
        var share = FileShareRead | FileShareWrite |
            (shareDelete ? FileShareDelete : 0);
        var flags = FileFlagBackupSemantics;
        ObserveNamespaceNativeOpen(hooks, normalizedPath, access, share, flags,
            PhysicalNamespaceOpenKind.DirectoryAuthority);
        SafeFileHandle handle;
        using (FileSystemManager.MeasureCurrentOperation("WindowsNative.CreateFileW.DirectoryAuthority"))
        {
            handle = CreateFile(
                ToWindowsExtendedPath(normalizedPath),
                access,
                share,
                IntPtr.Zero,
                OpenExisting,
                flags,
                IntPtr.Zero);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw CreateIoException(
                    $"Could not open {authorityName} directory authority.",
                    error);
            }
        }

        try
        {
            hooks?.BeforeDirectoryHandleValidation?.Invoke(normalizedPath);
            EnsureHandleMatchesExpectedPath(
                handle,
                normalizedPath,
                authorityName);
            return new StableDirectory(normalizedPath, handle);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static FileStream CreateNewWritableFile(
        StableDirectory parent,
        string expectedPath,
        string authorityName,
        bool asynchronous,
        bool shareDelete = false,
        bool requestDeleteAccess = true)
    {
        EnsureDirectChild(parent, expectedPath, authorityName);
        var normalizedPath = Path.GetFullPath(expectedPath);
        if (!OperatingSystem.IsWindows())
        {
            return new FileStream(
                normalizedPath,
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                shareDelete
                    ? FileShare.Read | FileShare.Delete
                    : FileShare.Read,
                bufferSize: 4096,
                asynchronous
                    ? FileOptions.Asynchronous | FileOptions.WriteThrough
                    : FileOptions.WriteThrough);
        }

        var flags = FileAttributeNormal | FileFlagWriteThrough;
        if (asynchronous)
            flags |= FileFlagOverlapped;
        var access =
            GenericRead | GenericWrite | SynchronizeAccess;
        if (requestDeleteAccess)
            access |= DeleteAccess;
        var handle = CreateFile(
            ToWindowsExtendedPath(normalizedPath),
            access,
            shareDelete
                ? FileShareRead | FileShareDelete
                : FileShareRead,
            IntPtr.Zero,
            CreateNew,
            flags,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw CreateIoException(
                $"Could not create {authorityName} file.",
                error);
        }

        try
        {
            EnsureHandleMatchesExpectedPath(
                handle,
                normalizedPath,
                authorityName);
            return new FileStream(
                handle,
                FileAccess.ReadWrite,
                bufferSize: 4096,
                isAsync: asynchronous);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal sealed class OriginalProtectedReadSharing(IOException failure) : IOException(failure.Message,failure)
    {
        internal IOException Original => (IOException)InnerException!;
    }

    internal static FileStream? OpenReadFile(
        StableDirectory parent,
        string expectedPath,
        string authorityName,
        bool asynchronous,
        bool shareDelete = false,
        Action? afterOpenedBeforeValidation = null,
        bool requireSingleLink = true,
        bool shareWrite = false,
        bool tagOriginalSharing = false,
        OrdinaryContentionWait.OriginalRead? originalRead = null,
        TrustedLocalFileScope? originalScope = null)
    {
        EnsureDirectChild(parent, expectedPath, authorityName);
        var normalizedPath = Path.GetFullPath(expectedPath);
        TrustedLocalFileScope.OriginalReadIdentity? observed = null;
        if (originalRead != null)
        {
            if (!tagOriginalSharing || originalScope == null)
                throw new InvalidOperationException("An original protected witness requires its exact sharing acquisition.");
            _ = originalRead.Observe(originalScope, normalizedPath, out observed);
        }
        FileStream stream;
        try
        {
            stream = new FileStream(
                normalizedPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read |
                (shareWrite ? FileShare.Write : 0) |
                (shareDelete ? FileShare.Delete : 0),
                bufferSize: 4096,
                asynchronous
                    ? FileOptions.Asynchronous | FileOptions.SequentialScan
                    : FileOptions.SequentialScan);
        }
        catch (FileNotFoundException)
        {
            if (originalRead != null) _ = originalRead.Observe(originalScope!, normalizedPath, out _);
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            if (originalRead != null) _ = originalRead.Observe(originalScope!, normalizedPath, out _);
            return null;
        }
        catch(IOException failure)when(tagOriginalSharing && FileSystemManager.IsSupportedConstructorSharingFailure(failure))
        {
            // Only the actual FileStream constructor, never path/handle/hook
            // validation or data/copy/close failures, can enter protected wait.
            originalRead?.MarkBusy(observed);
            throw new OriginalProtectedReadSharing(failure);
        }

        try
        {
            originalRead?.VerifyOpened(originalScope!, normalizedPath, stream);
            afterOpenedBeforeValidation?.Invoke();
            if (requireSingleLink)
            {
                EnsureRegularFileHandleMatchesExpectedPath(
                    stream.SafeFileHandle,
                    normalizedPath,
                    authorityName);
            }
            else
            {
                EnsureHandlePathMatchesExpectedPath(
                    stream.SafeFileHandle,
                    normalizedPath,
                    authorityName);
                EnsureOpenedObjectKind(
                    stream.SafeFileHandle,
                    expectedDirectory: false,
                    authorityName);
            }
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    internal static SafeFileHandle OpenForRename(
        StableDirectory parent,
        string expectedPath,
        bool isDirectory,
        string authorityName,
        bool writable = false,
        bool denyConcurrentWrites = false,
        bool requireSingleLink = true,
        bool tagPublicationSharing = false)
    {
        EnsureDirectChild(parent, expectedPath, authorityName);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Opened-handle rename is available only on Windows.");
        }

        var normalizedPath = Path.GetFullPath(expectedPath);
        var access = DeleteAccess | SynchronizeAccess | FileReadAttributes;
        if (!isDirectory)
            access |= GenericRead;
        if (!isDirectory && writable)
            access |= GenericWrite;
        if (isDirectory)
            access |= FileListDirectory;
        var flags = isDirectory
            ? FileFlagBackupSemantics
            : FileAttributeNormal;
        var handle = CreateFile(
            ToWindowsExtendedPath(normalizedPath),
            access,
            denyConcurrentWrites
                ? FileShareRead
                : FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            flags,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            var failure = CreateIoException($"Could not open {authorityName} source.", error);
            throw tagPublicationSharing
                ? OrdinaryContentionWait.TagNativePublicationOpenFailure(failure, error)
                : failure;
        }

        try
        {
            if (requireSingleLink)
            {
                EnsureHandleMatchesExpectedPath(
                    handle,
                    normalizedPath,
                    authorityName);
            }
            else
            {
                EnsureHandlePathMatchesExpectedPath(
                    handle,
                    normalizedPath,
                    authorityName);
            }
            EnsureOpenedObjectKind(
                handle,
                isDirectory,
                authorityName);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static void RenameOpenedObject(
        SafeFileHandle sourceHandle,
        string destinationPath,
        bool replaceExisting,
        string authorityName)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Opened-handle rename is available only on Windows.");
        }

        EnsureRegularFileHasSingleLink(sourceHandle, authorityName);
        var normalizedDestination = Path.GetFullPath(destinationPath);
        var fileNameBytes = Encoding.Unicode.GetBytes(
            ToWindowsExtendedPath(normalizedDestination));
        var rootDirectoryOffset = IntPtr.Size == 8 ? 8 : 4;
        var fileNameLengthOffset = rootDirectoryOffset + IntPtr.Size;
        var fileNameOffset = fileNameLengthOffset + sizeof(int);
        var bufferSize = checked(fileNameOffset + fileNameBytes.Length + sizeof(char));
        var buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            for (var index = 0; index < bufferSize; index++)
                Marshal.WriteByte(buffer, index, 0);
            Marshal.WriteByte(buffer, 0, replaceExisting ? (byte)1 : (byte)0);
            Marshal.WriteIntPtr(buffer, rootDirectoryOffset, IntPtr.Zero);
            Marshal.WriteInt32(
                buffer,
                fileNameLengthOffset,
                fileNameBytes.Length);
            Marshal.Copy(
                fileNameBytes,
                0,
                IntPtr.Add(buffer, fileNameOffset),
                fileNameBytes.Length);

            if (!SetFileInformationByHandle(
                    sourceHandle,
                    FileRenameInfo,
                    buffer,
                    (uint)bufferSize))
            {
                throw CreateIoException(
                    $"Could not publish {authorityName} opened object.",
                    Marshal.GetLastWin32Error());
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        EnsureHandleMatchesExpectedPath(
            sourceHandle,
            normalizedDestination,
            authorityName);
    }

    internal static void RenameOpenedObjectRelative(
        SafeFileHandle sourceHandle,
        StableDirectory destinationParent,
        string destinationPath,
        bool replaceExisting,
        string authorityName,
        bool requireSingleLink = true)
    {
        ArgumentNullException.ThrowIfNull(destinationParent);
        EnsureDirectChild(
            destinationParent,
            destinationPath,
            authorityName);
        if (!OperatingSystem.IsWindows() ||
            destinationParent.Handle is not { IsInvalid: false } parentHandle)
        {
            throw new PlatformNotSupportedException(
                "Retained-directory relative rename is available only on Windows.");
        }

        if (requireSingleLink)
            EnsureRegularFileHasSingleLink(sourceHandle, authorityName);
        var normalizedDestination = Path.GetFullPath(destinationPath);
        var fileNameBytes = Encoding.Unicode.GetBytes(
            Path.GetFileName(normalizedDestination));
        var rootDirectoryOffset = IntPtr.Size == 8 ? 8 : 4;
        var fileNameLengthOffset = rootDirectoryOffset + IntPtr.Size;
        var fileNameOffset = fileNameLengthOffset + sizeof(int);
        var unalignedBufferSize = checked(
            fileNameOffset + fileNameBytes.Length);
        var bufferSize = checked(
            (unalignedBufferSize + IntPtr.Size - 1) &
            ~(IntPtr.Size - 1));
        var buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            for (var index = 0; index < bufferSize; index++)
                Marshal.WriteByte(buffer, index, 0);
            Marshal.WriteByte(
                buffer,
                0,
                replaceExisting ? (byte)1 : (byte)0);
            Marshal.WriteIntPtr(
                buffer,
                rootDirectoryOffset,
                parentHandle.DangerousGetHandle());
            Marshal.WriteInt32(
                buffer,
                fileNameLengthOffset,
                fileNameBytes.Length);
            Marshal.Copy(
                fileNameBytes,
                0,
                IntPtr.Add(buffer, fileNameOffset),
                fileNameBytes.Length);

            var status = NtSetInformationFile(
                sourceHandle,
                out _,
                buffer,
                (uint)bufferSize,
                NtFileRenameInformation);
            if (status != 0)
            {
                var error = unchecked((int)RtlNtStatusToDosError(status));
                throw CreateIoException(
                    $"Could not publish {authorityName} opened object.",
                    error);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        if (requireSingleLink)
        {
            EnsureHandleMatchesExpectedPath(
                sourceHandle,
                normalizedDestination,
                authorityName);
        }
        else
        {
            EnsureHandlePathMatchesExpectedPath(
                sourceHandle,
                normalizedDestination,
                authorityName);
        }
    }

    // A metadata-only, non-following handle shares all ordinary access. It
    // grants no read/write authority and is closed before the data open.
    internal static FileIdentity? ObserveOrdinaryReadIdentity(string path)
    {
        var normalized = Path.GetFullPath(path);
        using var handle = CreateFile(ToWindowsExtendedPath(normalized), 0,
            FileShareRead | FileShareWrite | FileShareDelete, IntPtr.Zero, OpenExisting,
            FileFlagOpenReparsePoint | FileFlagBackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            if (error is ErrorFileNotFound or ErrorPathNotFound) return null;
            throw CreateIoException("Could not inspect the original ordinary read identity.", error);
        }
        var attributes = GetAttributeTag(handle, "original ordinary read");
        if ((attributes.FileAttributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new InvalidDataException("The named original is not a regular file.");
        return CaptureFileIdentity(handle, "original ordinary read");
    }

    internal static FileIdentity CaptureFileIdentity(
        SafeFileHandle handle,
        string authorityName)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Opened-file identity capture is available only on Windows.");
        }

        var standardInfo = GetStandardInfo(handle, authorityName);
        if (!GetFileInformationByHandleEx(
                handle,
                FileIdInfoClass,
                out FileIdInfo fileIdInfo,
                (uint)Marshal.SizeOf<FileIdInfo>()))
        {
            throw CreateIoException(
                $"Could not inspect {authorityName} file identity.",
                Marshal.GetLastWin32Error());
        }

        return new FileIdentity(
            fileIdInfo.VolumeSerialNumber,
            fileIdInfo.FileId.Low,
            fileIdInfo.FileId.High,
            standardInfo.Directory,
            standardInfo.NumberOfLinks);
    }

    internal static FileIdentity EnsureExactFileIdentity(
        SafeFileHandle handle,
        string expectedPath,
        FileIdentity expectedIdentity,
        string authorityName,
        bool requireSingleLink = true)
    {
        if (requireSingleLink)
        {
            EnsureHandleMatchesExpectedPath(
                handle,
                expectedPath,
                authorityName);
        }
        else
        {
            EnsureHandlePathMatchesExpectedPath(
                handle,
                expectedPath,
                authorityName);
        }
        var actual = CaptureFileIdentity(handle, authorityName);
        if (actual.VolumeSerialNumber != expectedIdentity.VolumeSerialNumber ||
            actual.FileIdLow != expectedIdentity.FileIdLow ||
            actual.FileIdHigh != expectedIdentity.FileIdHigh ||
            actual.IsDirectory != expectedIdentity.IsDirectory)
        {
            throw new InvalidDataException(
                $"{authorityName} physical identity changed.");
        }

        if (actual.IsDirectory)
        {
            throw new InvalidDataException(
                $"{authorityName} authority is not a regular file.");
        }

        if (requireSingleLink && actual.NumberOfLinks != 1)
        {
            throw new InvalidDataException(
                $"{authorityName} regular file must have exactly one physical link.");
        }

        return actual;
    }

    internal static FileIdentity EnsureExactDirectoryIdentity(
        StableDirectory directory,
        FileIdentity expectedIdentity,
        string authorityName)
    {
        if (!OperatingSystem.IsWindows() ||
            directory.Handle is not { IsInvalid: false } handle)
        {
            throw new PlatformNotSupportedException(
                "Opened-directory identity validation is available only on Windows.");
        }

        EnsureHandlePathMatchesExpectedPath(
            handle,
            directory.FullPath,
            authorityName);
        var actual = CaptureFileIdentity(handle, authorityName);
        if (actual.VolumeSerialNumber != expectedIdentity.VolumeSerialNumber ||
            actual.FileIdLow != expectedIdentity.FileIdLow ||
            actual.FileIdHigh != expectedIdentity.FileIdHigh ||
            !actual.IsDirectory ||
            !expectedIdentity.IsDirectory ||
            actual.NumberOfLinks != expectedIdentity.NumberOfLinks)
        {
            throw new InvalidDataException(
                $"{authorityName} physical directory identity changed.");
        }

        return actual;
    }

    internal static byte[] ReadOpenedFileBytes(
        SafeFileHandle handle,
        string authorityName)
    {
        try
        {
            var length = RandomAccess.GetLength(handle);
            if (length > int.MaxValue)
            {
                throw new InvalidDataException(
                    $"{authorityName} exceeds the supported in-memory size.");
            }

            var content = new byte[(int)length];
            var offset = 0;
            while (offset < content.Length)
            {
                var read = RandomAccess.Read(
                    handle,
                    content.AsSpan(offset),
                    offset);
                if (read <= 0)
                {
                    throw new EndOfStreamException(
                        $"Could not read all bytes from {authorityName}.");
                }

                offset += read;
            }

            return content;
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException(
                $"Could not read {authorityName} opened authority.",
                ex);
        }
    }

    internal static void WriteOpenedFileBytes(
        SafeFileHandle handle,
        ReadOnlySpan<byte> content,
        string authorityName)
    {
        try
        {
            RandomAccess.SetLength(handle, content.Length);
            var offset = 0;
            while (offset < content.Length)
            {
                RandomAccess.Write(
                    handle,
                    content[offset..],
                    offset);
                offset = content.Length;
            }

            RandomAccess.FlushToDisk(handle);
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException(
                $"Could not restore {authorityName} opened authority.",
                ex);
        }
    }

    internal static string ComputeOpenedFileSha256(
        SafeFileHandle handle,
        string authorityName)
    {
        try
        {
            var length = RandomAccess.GetLength(handle);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[64 * 1024];
            long offset = 0;
            while (offset < length)
            {
                var read = RandomAccess.Read(
                    handle,
                    buffer,
                    offset);
                if (read <= 0)
                {
                    throw new EndOfStreamException(
                        $"Could not read all bytes from {authorityName}.");
                }

                hash.AppendData(buffer, 0, read);
                offset += read;
            }

            return Convert.ToHexString(hash.GetHashAndReset())
                .ToLowerInvariant();
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException(
                $"Could not hash {authorityName} opened authority.",
                ex);
        }
    }

    internal static void CreateHardLinkRelative(
        StableDirectory linkParent,
        string linkPath,
        SafeFileHandle existingHandle,
        string existingPath,
        string authorityName)
    {
        ArgumentNullException.ThrowIfNull(linkParent);
        ArgumentNullException.ThrowIfNull(existingHandle);
        EnsureDirectChild(
            linkParent,
            linkPath,
            authorityName);
        if (!OperatingSystem.IsWindows() ||
            linkParent.Handle is not { IsInvalid: false } linkParentHandle)
        {
            throw new PlatformNotSupportedException(
                "Retained-authority hard links are available only on Windows.");
        }

        EnsureHandlePathMatchesExpectedPath(
            linkParentHandle,
            linkParent.FullPath,
            authorityName);
        EnsureHandlePathMatchesExpectedPath(
            existingHandle,
            existingPath,
            authorityName);
        if (ProbeNamespaceEntry(
                linkParent,
                linkPath,
                authorityName) !=
            NamespaceEntryKind.Missing)
        {
            throw new InvalidDataException(
                $"{authorityName} destination already exists.");
        }
        if (!CreateHardLink(
                ToWindowsExtendedPath(linkPath),
                ToWindowsExtendedPath(existingPath),
                IntPtr.Zero))
        {
            throw CreateIoException(
                $"Could not create {authorityName}.",
                Marshal.GetLastWin32Error());
        }

        EnsureHandlePathMatchesExpectedPath(
            linkParentHandle,
            linkParent.FullPath,
            authorityName);
        EnsureHandlePathMatchesExpectedPath(
            existingHandle,
            existingPath,
            authorityName);
    }

    internal static OpenedFileAuthority CaptureOpenedFileAuthority(
        SafeFileHandle handle,
        string expectedPath,
        string authorityName)
    {
        var identity = CaptureFileIdentity(handle, authorityName);
        if (identity.IsDirectory || identity.NumberOfLinks != 1)
        {
            throw new InvalidDataException(
                $"{authorityName} must be one single-link regular file.");
        }

        identity = EnsureExactFileIdentity(
            handle,
            expectedPath,
            identity,
            authorityName);
        return new OpenedFileAuthority(
            identity,
            ComputeOpenedFileSha256(handle, authorityName),
            RandomAccess.GetLength(handle));
    }

    internal static OpenedFileAuthority EnsureExactOpenedFileAuthority(
        SafeFileHandle handle,
        string expectedPath,
        FileIdentity expectedIdentity,
        string expectedSha256,
        string authorityName,
        long? expectedLength = null,
        uint expectedNumberOfLinks = 1)
    {
        var identity = EnsureExactFileIdentity(
            handle,
            expectedPath,
            expectedIdentity,
            authorityName,
            requireSingleLink:
                expectedNumberOfLinks == 1);
        if (identity.NumberOfLinks !=
            expectedNumberOfLinks)
        {
            throw new InvalidDataException(
                $"{authorityName} physical link count changed.");
        }
        var length = RandomAccess.GetLength(handle);
        if (expectedLength.HasValue &&
            length != expectedLength.Value)
        {
            throw new InvalidDataException(
                $"{authorityName} exact-byte length changed.");
        }
        var sha256 = ComputeOpenedFileSha256(handle, authorityName);
        if (!string.Equals(
                sha256,
                expectedSha256,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"{authorityName} exact-byte hash changed.");
        }

        return new OpenedFileAuthority(identity, sha256, length);
    }

    internal static void DeleteOpenedFile(
        SafeFileHandle handle,
        string authorityName)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Opened-file deletion is available only on Windows.");
        }

        EnsureOpenedObjectKind(
            handle,
            expectedDirectory: false,
            authorityName);
        MarkOpenedObjectForDeletion(handle, authorityName);
    }

    internal static void DeleteOpenedDirectory(
        SafeFileHandle handle,
        string authorityName)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Opened-directory deletion is available only on Windows.");
        }

        EnsureOpenedObjectKind(
            handle,
            expectedDirectory: true,
            authorityName);
        MarkOpenedObjectForDeletion(handle, authorityName);
    }

    internal static void ValidateExistingReplacementTarget(
        StableDirectory parent,
        string expectedPath,
        string authorityName)
    {
        EnsureDirectChild(parent, expectedPath, authorityName);
        if (!OperatingSystem.IsWindows())
            return;

        var normalizedPath = Path.GetFullPath(expectedPath);
        var handle = CreateFile(
            ToWindowsExtendedPath(normalizedPath),
            FileReadAttributes | SynchronizeAccess,
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            FileAttributeNormal,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            if (error is ErrorFileNotFound or ErrorPathNotFound)
                return;

            throw CreateIoException(
                $"Could not inspect {authorityName} replacement target.",
                error);
        }

        using (handle)
        {
            EnsureHandleMatchesExpectedPath(
                handle,
                normalizedPath,
                authorityName);
            EnsureOpenedObjectKind(
                handle,
                expectedDirectory: false,
                authorityName);
        }
    }

    internal static bool TryDeleteFile(
        StableDirectory parent,
        string expectedPath,
        string authorityName)
    {
        EnsureDirectChild(parent, expectedPath, authorityName);
        var normalizedPath = Path.GetFullPath(expectedPath);
        if (!OperatingSystem.IsWindows())
        {
            if (!File.Exists(normalizedPath))
                return false;
            File.Delete(normalizedPath);
            return true;
        }

        using var handle = OpenForDeletion(parent, normalizedPath, authorityName);
        if (handle == null) return false;
        MarkOpenedObjectForDeletion(handle, authorityName);
        return true;
    }

    // Separate the original native target acquisition from irreversible
    // deletion. Existing private cleanup callers keep their old behavior.
    internal static SafeFileHandle? OpenForDeletion(
        StableDirectory parent, string expectedPath, string authorityName,
        bool tagPublicationSharing = false)
    {
        EnsureDirectChild(parent, expectedPath, authorityName);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Opened-target deletion is available only on Windows.");
        var normalizedPath = Path.GetFullPath(expectedPath);
        var handle = CreateFile(
            ToWindowsExtendedPath(normalizedPath),
            DeleteAccess | FileReadAttributes | SynchronizeAccess,
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            FileAttributeNormal | FileFlagOpenReparsePoint,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            if (error is ErrorFileNotFound or ErrorPathNotFound)
                return null;
            var failure = CreateIoException($"Could not open {authorityName} deletion target.", error);
            throw tagPublicationSharing
                ? OrdinaryContentionWait.TagNativePublicationOpenFailure(failure, error)
                : failure;
        }
        try
        {
            EnsureHandleMatchesExpectedPath(handle, normalizedPath, authorityName, FileNameOpened);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static bool TryDeleteTree(
        string expectedPath,
        string authorityName)
    {
        var normalizedPath = Path.GetFullPath(expectedPath).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        var parentPath = Path.GetDirectoryName(normalizedPath);
        if (parentPath == null)
        {
            throw new InvalidDataException(
                $"{authorityName} tree has no parent directory.");
        }

        if (!OperatingSystem.IsWindows())
        {
            if (!Directory.Exists(normalizedPath))
                return false;
            DeleteTreeFallback(normalizedPath);
            return true;
        }

        using var parent = OpenStableDirectory(parentPath, authorityName);
        return TryDeleteEntry(parent, normalizedPath, authorityName);
    }

    internal static bool TryDeleteTree(
        StableDirectory parent,
        string expectedPath,
        string authorityName)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return TryDeleteEntry(
            parent,
            Path.GetFullPath(expectedPath),
            authorityName);
    }

    internal static bool TryDeleteDirectoryTree(
        string expectedPath,
        string authorityName,
        bool requireSingleFileLinks = true)
    {
        var normalizedPath = Path.GetFullPath(expectedPath).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        var parentPath = Path.GetDirectoryName(normalizedPath);
        if (parentPath == null)
        {
            throw new InvalidDataException(
                $"{authorityName} tree has no parent directory.");
        }

        if (!OperatingSystem.IsWindows())
        {
            if (!File.Exists(normalizedPath) &&
                !Directory.Exists(normalizedPath))
            {
                return false;
            }

            var attributes = File.GetAttributes(normalizedPath);
            if ((attributes & FileAttributes.Directory) == 0 ||
                (attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException(
                    $"{authorityName} target is not a physical directory.");
            }

            DeleteTreeFallback(normalizedPath);
            return true;
        }

        using var parent = OpenStableDirectory(parentPath, authorityName);
        return TryDeleteEntry(
            parent,
            normalizedPath,
            authorityName,
            requirePhysicalDirectory: true,
            requireSingleFileLinks: requireSingleFileLinks);
    }

    internal static bool TryDeleteDirectoryTree(
        StableDirectory parent,
        string expectedPath,
        string authorityName,
        bool requireSingleFileLinks = true)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return TryDeleteEntry(
            parent,
            Path.GetFullPath(expectedPath),
            authorityName,
            requirePhysicalDirectory: true,
            requireSingleFileLinks: requireSingleFileLinks);
    }

    internal static bool TryDeleteDirectoryTree(
        StableDirectory parent,
        string expectedPath,
        string authorityName,
        FileIdentity expectedIdentity,
        bool requireSingleFileLinks = true)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(expectedIdentity);
        if (!TryDeleteEntry(
                parent,
                Path.GetFullPath(expectedPath),
                authorityName,
                requirePhysicalDirectory: true,
                requireSingleFileLinks: requireSingleFileLinks,
                expectedIdentity: expectedIdentity))
        {
            throw new InvalidDataException(
                $"{authorityName} retained directory disappeared before cleanup.");
        }

        return true;
    }

    internal static bool TryDeleteEmptyDirectory(
        StableDirectory parent,
        string expectedPath,
        string authorityName)
    {
        EnsureDirectChild(parent, expectedPath, authorityName);
        var normalizedPath = Path.GetFullPath(expectedPath);
        if (!OperatingSystem.IsWindows())
        {
            if (!Directory.Exists(normalizedPath))
                return false;
            Directory.Delete(normalizedPath, recursive: false);
            return true;
        }

        var handle = CreateFile(
            ToWindowsExtendedPath(normalizedPath),
            DeleteAccess | FileReadAttributes | SynchronizeAccess |
            FileListDirectory,
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            FileFlagBackupSemantics | FileFlagOpenReparsePoint,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            if (error is ErrorFileNotFound or ErrorPathNotFound)
                return false;
            throw CreateIoException(
                $"Could not open {authorityName} empty directory.",
                error);
        }

        using (handle)
        {
            EnsureHandleMatchesExpectedPath(
                handle,
                normalizedPath,
                authorityName,
                FileNameOpened);
            var attributeTag = GetAttributeTag(handle, authorityName);
            if ((attributeTag.FileAttributes & FileAttributes.Directory) == 0 ||
                (attributeTag.FileAttributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException(
                    $"{authorityName} target is not a physical directory.");
            }

            MarkOpenedObjectForDeletion(handle, authorityName);
        }

        return true;
    }

    /// <summary>
    /// Checks <paramref name="handle"/> against <paramref name="expectedPath"/> and then the existing regular-file single-link constraint; other platforms return without these checks.
    /// </summary>
    /// <param name="handle">
    /// The caller-owned opened handle; this check does not dispose it.
    /// </param>
    /// <param name="expectedPath">
    /// The expected physical path compared with the opened handle name.
    /// </param>
    /// <param name="authorityName">
    /// The description retained in existing authority refusals.
    /// </param>
    /// <param name="flags">
    /// Native final-name flags; zero retains the existing normalized-name request.
    /// </param>
    internal static void EnsureHandleMatchesExpectedPath(
        SafeFileHandle handle,
        string expectedPath,
        string authorityName,
        uint flags = 0)
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var operationTiming = FileSystemManager.MeasureCurrentOperation("PhysicalFileAuthority.ValidateHandle");
        EnsureHandlePathMatchesExpectedPath(
            handle,
            expectedPath,
            authorityName,
            flags);
        EnsureRegularFileHasSingleLink(handle, authorityName);
    }

    /// <summary>
    /// Compares the Windows name of <paramref name="handle"/> with <paramref name="expectedPath"/>; other platforms return without this comparison.
    /// </summary>
    /// <param name="handle">
    /// The caller-owned opened handle; this check does not dispose it.
    /// </param>
    /// <param name="expectedPath">
    /// The expected physical path compared with the opened handle name.
    /// </param>
    /// <param name="authorityName">
    /// The description retained in existing authority refusals.
    /// </param>
    /// <param name="flags">
    /// Native final-name flags; zero retains the existing normalized-name request.
    /// </param>
    internal static void EnsureHandlePathMatchesExpectedPath(
        SafeFileHandle handle,
        string expectedPath,
        string authorityName,
        uint flags = 0)
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var operationTiming = FileSystemManager.MeasureCurrentOperation("PhysicalFileAuthority.ValidateHandlePath");
        var openedPath = NormalizeWindowsHandlePath(GetFinalPath(handle, flags));
        var normalizedExpectedPath = NormalizeWindowsHandlePath(expectedPath);
        if (!PathsEqual(openedPath, normalizedExpectedPath))
        {
            throw new InvalidDataException(
                $"{authorityName} handle resolved outside its physical authority path.");
        }
    }

    internal static void EnsureRegularFileHandleMatchesExpectedPath(
        SafeFileHandle handle,
        string expectedPath,
        string authorityName,
        uint flags = 0)
    {
        EnsureHandleMatchesExpectedPath(
            handle,
            expectedPath,
            authorityName,
            flags);
        if (OperatingSystem.IsWindows())
        {
            EnsureOpenedObjectKind(
                handle,
                expectedDirectory: false,
                authorityName);
        }
    }

    /// <summary>
    /// Reads the native final name of <paramref name="handle"/>, retrying with the required buffer capacity and retaining native error capture.
    /// </summary>
    /// <param name="handle">
    /// The caller-owned handle whose final native name is requested.
    /// </param>
    /// <param name="flags">
    /// Native final-name flags; zero retains the existing normalized-name request.
    /// </param>
    /// <returns>
    /// The native handle path before the caller applies Windows path normalization.
    /// </returns>
    internal static string GetFinalPath(
        SafeFileHandle handle,
        uint flags = 0)
    {
        var capacity = 512;
        while (true)
        {
            var buffer = new StringBuilder(capacity);
            uint length;
            using (FileSystemManager.MeasureCurrentOperation("WindowsNative.GetFinalPathNameByHandle"))
            {
                length = GetFinalPathNameByHandle(
                    handle,
                    buffer,
                    (uint)buffer.Capacity,
                    flags);
                if (length == 0)
                {
                    throw new IOException(
                        "Could not resolve an opened physical file handle.",
                        new Win32Exception(Marshal.GetLastWin32Error()));
                }
            }

            if (length < buffer.Capacity)
                return buffer.ToString();
            capacity = checked((int)length + 1);
        }
    }

    internal static string NormalizeWindowsHandlePath(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return Path.GetFullPath(@"\\" + path[8..]);
        if (path.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
            return Path.GetFullPath(path[4..]);
        return Path.GetFullPath(path);
    }

    private static void MarkOpenedObjectForDeletion(
        SafeFileHandle handle,
        string authorityName)
    {
        var disposition = new FileDisposition
        {
            DeleteFile = true
        };
        if (!SetFileInformationByHandle(
                handle,
                FileDispositionInfo,
                ref disposition,
                (uint)Marshal.SizeOf<FileDisposition>()))
        {
            throw CreateIoException(
                $"Could not delete {authorityName} opened object.",
                Marshal.GetLastWin32Error());
        }
    }

    private static bool TryDeleteEntry(
        StableDirectory parent,
        string expectedPath,
        string authorityName,
        bool requirePhysicalDirectory = false,
        bool requireSingleFileLinks = true,
        FileIdentity? expectedIdentity = null)
    {
        EnsureDirectChild(parent, expectedPath, authorityName);
        var normalizedPath = Path.GetFullPath(expectedPath);
        SafeFileHandle? handle = null;
        FileAttributeTag attributeTag = default;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var expectedDirectory = Directory.Exists(normalizedPath);
            var access = DeleteAccess | FileReadAttributes | SynchronizeAccess;
            if (expectedDirectory)
                access |= FileListDirectory;
            var flags = FileFlagOpenReparsePoint |
                        (expectedDirectory
                            ? FileFlagBackupSemantics
                            : FileAttributeNormal);
            handle = CreateFile(
                ToWindowsExtendedPath(normalizedPath),
                access,
                FileShareRead | FileShareWrite,
                IntPtr.Zero,
                OpenExisting,
                flags,
                IntPtr.Zero);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                handle.Dispose();
                handle = null;
                if (error is ErrorFileNotFound or ErrorPathNotFound)
                    return false;
                throw CreateIoException(
                    $"Could not open {authorityName} tree entry.",
                    error);
            }

            try
            {
                if (requireSingleFileLinks)
                {
                    EnsureHandleMatchesExpectedPath(
                        handle,
                        normalizedPath,
                        authorityName,
                        FileNameOpened);
                }
                else
                {
                    EnsureHandlePathMatchesExpectedPath(
                        handle,
                        normalizedPath,
                        authorityName,
                        FileNameOpened);
                }
                attributeTag = GetAttributeTag(handle, authorityName);
                var actualDirectory =
                    (attributeTag.FileAttributes & FileAttributes.Directory) != 0;
                if (expectedIdentity != null)
                {
                    var actualIdentity =
                        CaptureFileIdentity(
                            handle,
                            authorityName);
                    if (actualIdentity.VolumeSerialNumber !=
                        expectedIdentity.VolumeSerialNumber ||
                        actualIdentity.FileIdLow !=
                        expectedIdentity.FileIdLow ||
                        actualIdentity.FileIdHigh !=
                        expectedIdentity.FileIdHigh ||
                        actualIdentity.IsDirectory !=
                        expectedIdentity.IsDirectory)
                    {
                        throw new InvalidDataException(
                            $"{authorityName} retained directory identity changed before cleanup.");
                    }
                }

                if (actualDirectory == expectedDirectory)
                    break;
            }
            catch
            {
                handle.Dispose();
                throw;
            }

            handle.Dispose();
            handle = null;
        }

        if (handle == null)
        {
            throw new IOException(
                $"{authorityName} tree entry changed type repeatedly.");
        }

        using (handle)
        {
            var isDirectory =
                (attributeTag.FileAttributes & FileAttributes.Directory) != 0;
            var isReparsePoint =
                (attributeTag.FileAttributes & FileAttributes.ReparsePoint) != 0;
            if (requirePhysicalDirectory &&
                (!isDirectory || isReparsePoint))
            {
                throw new InvalidDataException(
                    $"{authorityName} target is not a physical directory.");
            }

            if (isDirectory && !isReparsePoint)
            {
                using var directory = new StableDirectory(
                    normalizedPath,
                    new SafeFileHandle(
                        handle.DangerousGetHandle(),
                        ownsHandle: false));
                foreach (var child in Directory.EnumerateFileSystemEntries(
                             normalizedPath,
                             "*",
                             SearchOption.TopDirectoryOnly).ToArray())
                {
                    TryDeleteEntry(
                        directory,
                        child,
                        authorityName,
                        requireSingleFileLinks: requireSingleFileLinks);
                }
            }

            if ((attributeTag.FileAttributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(
                    normalizedPath,
                    attributeTag.FileAttributes & ~FileAttributes.ReadOnly);
            }

            MarkOpenedObjectForDeletion(handle, authorityName);
        }

        return true;
    }

    /// <summary>
    /// Reads the Windows attribute tag for <paramref name="handle"/> and preserves the existing native-error refusal.
    /// </summary>
    /// <param name="handle">
    /// The caller-owned opened handle to inspect.
    /// </param>
    /// <param name="authorityName">
    /// The description retained in the existing native-error refusal.
    /// </param>
    /// <returns>
    /// The native attribute and reparse-tag data for the opened object.
    /// </returns>
    private static FileAttributeTag GetAttributeTag(
        SafeFileHandle handle,
        string authorityName)
    {
        using var operationTiming = FileSystemManager.MeasureCurrentOperation("WindowsNative.GetFileInformationByHandleEx.AttributeTag");
        if (!GetFileInformationByHandleEx(
                handle,
                FileAttributeTagInfo,
                out FileAttributeTag attributeTag,
                (uint)Marshal.SizeOf<FileAttributeTag>()))
        {
            throw CreateIoException(
                $"Could not inspect {authorityName} opened object.",
                Marshal.GetLastWin32Error());
        }

        return attributeTag;
    }

    private static void EnsureRegularFileHasSingleLink(
        SafeFileHandle handle,
        string authorityName)
    {
        var standardInfo = GetStandardInfo(handle, authorityName);

        if (!standardInfo.Directory && standardInfo.NumberOfLinks != 1)
        {
            throw new InvalidDataException(
                $"{authorityName} regular file must have exactly one physical link.");
        }
    }

    private static void EnsureOpenedObjectKind(
        SafeFileHandle handle,
        bool expectedDirectory,
        string authorityName)
    {
        var standardInfo = GetStandardInfo(handle, authorityName);
        if (standardInfo.Directory != expectedDirectory)
        {
            throw new InvalidDataException(
                expectedDirectory
                    ? $"{authorityName} source is not a physical directory."
                    : $"{authorityName} source is not a regular file.");
        }
    }

    /// <summary>
    /// Reads the Windows standard information for <paramref name="handle"/> and preserves the existing native-error refusal.
    /// </summary>
    /// <param name="handle">
    /// The caller-owned opened handle to inspect.
    /// </param>
    /// <param name="authorityName">
    /// The description retained in the existing native-error refusal.
    /// </param>
    /// <returns>
    /// The native standard information, including directory kind and link count.
    /// </returns>
    private static FileStandardInfo GetStandardInfo(
        SafeFileHandle handle,
        string authorityName)
    {
        using var operationTiming = FileSystemManager.MeasureCurrentOperation("WindowsNative.GetFileInformationByHandleEx.StandardInfo");
        if (!GetFileInformationByHandleEx(
                handle,
                FileStandardInfoClass,
                out FileStandardInfo standardInfo,
                (uint)Marshal.SizeOf<FileStandardInfo>()))
        {
            throw CreateIoException(
                $"Could not inspect {authorityName} file authority.",
                Marshal.GetLastWin32Error());
        }

        return standardInfo;
    }

    private static void DeleteTreeFallback(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            if ((attributes & FileAttributes.Directory) != 0)
                Directory.Delete(path, recursive: false);
            else
                File.Delete(path);
            return;
        }

        foreach (var child in Directory.EnumerateFileSystemEntries(
                     path,
                     "*",
                     SearchOption.TopDirectoryOnly))
        {
            var childAttributes = File.GetAttributes(child);
            if ((childAttributes & FileAttributes.Directory) != 0 &&
                (childAttributes & FileAttributes.ReparsePoint) == 0)
            {
                DeleteTreeFallback(child);
            }
            else if ((childAttributes & FileAttributes.Directory) != 0)
            {
                Directory.Delete(child, recursive: false);
            }
            else
            {
                if ((childAttributes & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(
                        child,
                        childAttributes & ~FileAttributes.ReadOnly);
                }

                File.Delete(child);
            }
        }

        if ((attributes & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        Directory.Delete(path, recursive: false);
    }

    private static void EnsureDirectChild(
        StableDirectory parent,
        string expectedPath,
        string authorityName)
    {
        var normalizedParent = Path.GetFullPath(
            Path.GetDirectoryName(expectedPath)
            ?? throw new InvalidDataException(
                $"{authorityName} file has no parent directory."));
        if (!PathsEqual(parent.FullPath, normalizedParent))
        {
            throw new InvalidDataException(
                $"{authorityName} operation does not match its directory authority.");
        }
    }

    private static StableDirectory ReopenRetainedDirectory(
        StableDirectory retained,
        string authorityName)
    {
        var reopened = OpenStableDirectory(
            retained.FullPath,
            authorityName);
        if (!OperatingSystem.IsWindows())
            return reopened;

        try
        {
            var retainedHandle = retained.Handle;
            if (retainedHandle == null ||
                retainedHandle.IsInvalid ||
                retainedHandle.IsClosed)
            {
                throw new ObjectDisposedException(
                    nameof(StableDirectory),
                    $"{authorityName} retained directory authority is closed.");
            }

            var reopenedHandle = reopened.Handle
                ?? throw new ObjectDisposedException(
                    nameof(StableDirectory),
                    $"{authorityName} reopened directory authority is closed.");
            var expected = CaptureFileIdentity(
                retainedHandle,
                authorityName);
            var actual = CaptureFileIdentity(
                reopenedHandle,
                authorityName);
            if (!expected.IsDirectory ||
                !actual.IsDirectory ||
                actual.VolumeSerialNumber !=
                expected.VolumeSerialNumber ||
                actual.FileIdLow != expected.FileIdLow ||
                actual.FileIdHigh != expected.FileIdHigh)
            {
                throw new InvalidDataException(
                    $"{authorityName} retained physical root identity changed.");
            }

            return reopened;
        }
        catch
        {
            reopened.Dispose();
            throw;
        }
    }

    private static bool IsSameOrDescendant(
        string candidatePath,
        string rootPath)
    {
        if (PathsEqual(candidatePath, rootPath))
            return true;
        var rootWithSeparator = rootPath.EndsWith(Path.DirectorySeparatorChar) ||
                                rootPath.EndsWith(Path.AltDirectorySeparatorChar)
            ? rootPath
            : rootPath + Path.DirectorySeparatorChar;
        return candidatePath.StartsWith(
            rootWithSeparator,
            OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(
            Path.GetFullPath(left).TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar),
            Path.GetFullPath(right).TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar),
            OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);

    internal static string ToWindowsExtendedPath(string path)
    {
        var normalized = Path.GetFullPath(path);
        if (normalized.StartsWith(@"\\?\", StringComparison.Ordinal))
            return normalized;
        if (normalized.StartsWith(@"\\", StringComparison.Ordinal))
            return @"\\?\UNC\" + normalized[2..];
        return @"\\?\" + normalized;
    }

    private static Exception CreateIoException(
        string message,
        int error) =>
        error == ErrorAccessDenied
            ? new UnauthorizedAccessException(message, new Win32Exception(error))
            : new IOException(message, new Win32Exception(error));

    [StructLayout(LayoutKind.Sequential)]
    private struct FileDisposition
    {
        [MarshalAs(UnmanagedType.Bool)]
        internal bool DeleteFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTag
    {
        internal FileAttributes FileAttributes;
        internal uint ReparseTag;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileStandardInfo
    {
        internal long AllocationSize;
        internal long EndOfFile;
        internal uint NumberOfLinks;

        [MarshalAs(UnmanagedType.U1)]
        internal bool DeletePending;

        [MarshalAs(UnmanagedType.U1)]
        internal bool Directory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileId128
    {
        internal ulong Low;
        internal ulong High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInfo
    {
        internal ulong VolumeSerialNumber;
        internal FileId128 FileId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport(
        "kernel32.dll",
        EntryPoint = "CreateDirectoryW",
        CharSet = CharSet.Unicode,
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectory(
        string lpPathName,
        IntPtr lpSecurityAttributes);

    [DllImport(
        "kernel32.dll",
        EntryPoint = "CreateHardLinkW",
        CharSet = CharSet.Unicode,
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(
        string lpFileName,
        string lpExistingFileName,
        IntPtr lpSecurityAttributes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle hFile,
        int fileInformationClass,
        IntPtr lpFileInformation,
        uint dwBufferSize);

    [DllImport("ntdll.dll")]
    private static extern int NtSetInformationFile(
        SafeFileHandle fileHandle,
        out IoStatusBlock ioStatusBlock,
        IntPtr fileInformation,
        uint length,
        int fileInformationClass);

    [DllImport("ntdll.dll")]
    private static extern uint RtlNtStatusToDosError(int status);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle hFile,
        int fileInformationClass,
        ref FileDisposition lpFileInformation,
        uint dwBufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle hFile,
        int fileInformationClass,
        out FileAttributeTag lpFileInformation,
        uint dwBufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle hFile,
        int fileInformationClass,
        out FileStandardInfo lpFileInformation,
        uint dwBufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle hFile,
        int fileInformationClass,
        out FileIdInfo lpFileInformation,
        uint dwBufferSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        internal IntPtr Status;
        internal nuint Information;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(
        SafeFileHandle hFile,
        StringBuilder lpszFilePath,
        uint cchFilePath,
        uint dwFlags);
}
