using Microsoft.Win32.SafeHandles;

namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    // One original canonical removal. Only the actual pre-effect acquisition
    // may wait; validation callbacks, receipts and the deletion itself run once.
    private async Task<CanonicalMutationPublication?> DeleteCanonicalOriginalAsync(
        string relativePath, string fullPath, CanonicalWriteLease? declaredLease,
        bool capturePublication, PhysicalFileAuthority.FileIdentity? expectedIdentity = null,
        string? expectedSha256 = null)
    {
        var receipt = capturePublication || expectedIdentity != null;
        var authorityName = expectedIdentity != null ? "Identity-bound canonical deletion"
            : receipt ? "Canonical file deletion receipt" : "Canonical file deletion";
        var scope = new TrustedLocalFileScope([GameSessionPath]);
        var original = new OrdinaryContentionWait.OriginalRead();
        var contention = new OrdinaryContentionWait();
        var pulse = declaredLease?.OriginalCommandSharingWait;
        var validate = declaredLease?.ValidateOriginalCommandWait;
        var originalAdmission = declaredLease?.MainAdmission;
        if (originalAdmission == null)
            for (var frame = MainAdmissions.Value; frame != null; frame = frame.Parent)
                if (!frame.Closed && frame.Acquired && frame.PhysicalScope && frame.RootIdentity == CanonicalRootAuthorityIdentity)
                {
                    originalAdmission = frame;
                    break;
                }

        void ValidateOriginal()
        {
            if (originalAdmission is not { Closed: false, Acquired: true, PhysicalScope: true } ||
                originalAdmission.RootIdentity != CanonicalRootAuthorityIdentity)
                throw new InvalidDataException("Canonical deletion lost its original admission while waiting.");
            if (declaredLease != null)
            {
                EnsureValidCanonicalWriteLease(declaredLease);
                declaredLease.EnsureNoPendingLocalDecision();
                if (!ReferenceEquals(declaredLease.MainAdmission, originalAdmission) ||
                    !ReferenceEquals(declaredLease.OriginalCommandSharingWait, pulse) ||
                    !ReferenceEquals(declaredLease.ValidateOriginalCommandWait, validate))
                    throw new InvalidDataException("Canonical deletion lost its original command while waiting.");
            }
            validate?.Invoke();
        }

        await InvokeBeforeCanonicalMutationBoundaryAsync(relativePath);
        var waited = false;
        var validatedCallbackRan = false;
        while (true)
        {
            if (waited) ValidateOriginal();
            using (var parent = EnsureStableCanonicalParent(relativePath, fullPath))
            {
                EnsureCanonicalMutationBoundary(relativePath, fullPath);
                if (!receipt && !validatedCallbackRan)
                {
                    await InvokeAfterCanonicalMutationBoundaryValidatedAsync(relativePath);
                    validatedCallbackRan = true;
                }

                // Existing receipt-bearing deletion is Windows-only when a
                // real target exists. Preserve its missing-target control.
                if (receipt)
                {
                    var entry = PhysicalFileAuthority.ProbeNamespaceEntry(parent, fullPath, authorityName);
                    if (entry == PhysicalFileAuthority.NamespaceEntryKind.Missing)
                    {
                        if (expectedIdentity != null || waited)
                            throw new InvalidDataException("The expected canonical deletion target disappeared.");
                        await InvokeAfterCanonicalMutationBoundaryValidatedAsync(relativePath);
                        return null;
                    }
                    if (entry != PhysicalFileAuthority.NamespaceEntryKind.RegularFile)
                        throw new InvalidDataException("Canonical deletion receipt requires one physical regular file.");
                    if (!OperatingSystem.IsWindows())
                        throw new PlatformNotSupportedException("Opened-handle deletion receipt is available only on Windows.");
                }

                if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())
                {
                    PhysicalFileAuthority.TryDeleteFile(parent, fullPath, authorityName);
                    return null;
                }

                _ = original.Observe(scope, fullPath, out var observed);
                if (expectedIdentity != null &&
                    observed != new TrustedLocalFileScope.OriginalReadIdentity(
                        expectedIdentity.VolumeSerialNumber, expectedIdentity.FileIdLow, expectedIdentity.FileIdHigh))
                    throw new InvalidDataException("The identity-bound canonical deletion target changed.");
                if (observed == null)
                {
                    if (receipt)
                        throw new InvalidDataException("The canonical deletion receipt lost its target.");
                    return null;
                }

                if (OperatingSystem.IsLinux())
                {
                    // POSIX unlink does not honor an existing advisory lock.
                    // Cooperate with the game's actual FileStream sharing
                    // mechanism before deleting the original named file.
                    FileStream? target = null;
                    try
                    {
                        target = OrdinaryContentionWait.OpenPublicationFile(fullPath, FileMode.Open,
                            FileAccess.Read, FileShare.None);
                    }
                    catch (FileNotFoundException)
                    {
                        _ = original.Observe(scope, fullPath, out _);
                        return null;
                    }
                    catch (DirectoryNotFoundException)
                    {
                        _ = original.Observe(scope, fullPath, out _);
                        return null;
                    }
                    catch (IOException failure) when (OrdinaryContentionWait.IsPublicationConstructorSharing(failure))
                    {
                        original.MarkBusy(observed);
                    }

                    if (target != null)
                    {
                        using (target)
                        {
                            original.VerifyOpened(scope, fullPath, target.SafeFileHandle, requireCurrentMatch: true);
                            if (waited) ValidateOriginal();
                            PhysicalFileAuthority.TryDeleteFile(parent, fullPath, authorityName);
                            return null;
                        }
                    }
                }
                else
                {
                    SafeFileHandle? target = null;
                    var busy = false;
                    try
                    {
                        target = receipt
                            ? PhysicalFileAuthority.OpenForRename(parent, fullPath, isDirectory: false,
                                authorityName, denyConcurrentWrites: true, tagPublicationSharing: true)
                            : PhysicalFileAuthority.OpenForDeletion(parent, fullPath, authorityName,
                                tagPublicationSharing: true);
                    }
                    catch (IOException failure) when (OrdinaryContentionWait.IsPublicationConstructorSharing(failure))
                    {
                        original.MarkBusy(observed);
                        busy = true;
                    }
                    if (!busy)
                    {
                        if (target == null)
                        {
                            _ = original.Observe(scope, fullPath, out _);
                            return null;
                        }
                        using (target)
                        {
                            original.VerifyOpened(scope, fullPath, target, requireCurrentMatch: true);
                            if (waited) ValidateOriginal();
                            if (!receipt)
                            {
                                PhysicalFileAuthority.DeleteOpenedFile(target, authorityName);
                                return null;
                            }

                            var deletedAuthority = expectedIdentity == null
                                ? PhysicalFileAuthority.CaptureOpenedFileAuthority(target, fullPath, authorityName)
                                : null;
                            var identity = expectedIdentity ?? deletedAuthority!.Identity;
                            var sha256 = expectedSha256 ?? deletedAuthority!.Sha256;
                            if (expectedIdentity != null)
                                PhysicalFileAuthority.EnsureExactOpenedFileAuthority(target, fullPath, identity,
                                    sha256, authorityName);
                            await InvokeAfterCanonicalMutationBoundaryValidatedAsync(relativePath);
                            PhysicalFileAuthority.EnsureExactOpenedFileAuthority(target, fullPath, identity,
                                sha256, authorityName + " final authority");
                            PhysicalFileAuthority.DeleteOpenedFile(target, authorityName);
                            return capturePublication
                                ? new CanonicalMutationPublication(CanonicalMutationOperation.Delete, identity, sha256)
                                : null;
                        }
                    }
                }
            }
            // Parent/target authority from the failed attempt was released.
            // Progress pulses belong to the existing command, not another
            // acquisition or attempt to execute the deletion.
            waited = true;
            ValidateOriginal();
            if (pulse != null) await pulse();
            await contention.WaitAsync(keepAlive: pulse);
        }
    }
}
