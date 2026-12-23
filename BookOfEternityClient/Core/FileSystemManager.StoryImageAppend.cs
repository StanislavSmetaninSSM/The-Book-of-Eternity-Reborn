using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;

namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    // Opted in only by the ordinary story writer. Browser, QTE witness and
    // worker-audit appends retain their original publication contracts.
    private async Task<bool> TryAppendOrdinaryStoryImageAsync(
        CanonicalWriteLease lease, string relativePath, string content)
    {
        if (HasBrowserOriginalOperation || lease.BrowserLocalAccess != null || lease.WorkerPurpose != null ||
            !UsesTrustedLocalWriter(lease, relativePath))
            return false;

        using var mutation = BeginValidationMutation(lease);
        EnsureWorkerGeneralMutationAllowed(lease);
        lease.EnsureNoPendingLocalDecision();
        var suffix = Encoding.UTF8.GetBytes(content);
        EnsureWorkerAuditAppend(lease, relativePath, suffix);
        var open = await OpenOrdinaryReadFileAsync(lease,relativePath,retryTransientOpen:true,waitForExactSharing:true);
        if (open == null) return false; // Preserve the original creation/BOM and admission path.

        const string area = "story-staging";
        string? root = null;
        Exception? operationFailure = null;
        try
        {
            var length = open.Length;
            var stagedLength = checked(length + suffix.LongLength);
            string beforeHash;
            string afterHash;
            string staged;
            await using (open)
            {
                try
                {
                    root = CreateRuntimeStagingRoot(area);
                    staged = Path.Combine(root, "after");
                    await using var target = await CreateRuntimeStagedFileAsync(staged);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = ArrayPool<byte>.Shared.Rent(TrustedLocalFileImage.CopyBufferSize);
                    try
                    {
                        for (var remaining = length; remaining > 0;)
                        {
                            int count = await open.Stream.ReadAsync(
                                buffer.AsMemory(0, (int)Math.Min(remaining, TrustedLocalFileImage.CopyBufferSize)));
                            if (count == 0)
                                throw new InvalidDataException("The ordinary story append source was truncated.");
                            hash.AppendData(buffer, 0, count);
                            await target.Stream.WriteAsync(buffer.AsMemory(0, count));
                            remaining -= count;
                        }
                        if (open.Stream.Position != length || open.Stream.Length != length)
                            throw new InvalidDataException("The ordinary story append source changed length.");
                        beforeHash = Convert.ToHexString(hash.GetCurrentHash());
                        hash.AppendData(suffix);
                        afterHash = Convert.ToHexString(hash.GetHashAndReset());
                        await target.Stream.WriteAsync(suffix);
                        await target.Stream.FlushAsync();
                        open.Complete();
                    }
                    finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
                }
                catch
                {
                    open.Abandon();
                    throw;
                }
            }

            var before = TrustedLocalFileImage.FromObservedFile(
                new TrustedLocalFileScope([GameSessionPath]), ResolvePath(relativePath), length, beforeHash);
            var after = TrustedLocalFileImage.FromObservedFile(
                new TrustedLocalFileScope([root]), staged, stagedLength, afterHash);
            // Match the original append: generation creation is separate from
            // story publication, and an existing generation cannot be replaced.
            VerifyCurrentSessionOperation(lease);
            var generation = GetOrCreateSessionGeneration(lease);
            EnsureWorkerAuditAppend(lease, relativePath, suffix);
            RequireCommittedLocalPublication(await PublishLocalImageFilesAsync(lease,
                [new(relativePath, before, after)], validatePreparedNamespace: () =>
                {
                    VerifyCurrentSessionOperation(lease);
                    if (!IsCurrentSessionGeneration(lease, generation))
                        throw new InvalidDataException("The session generation changed before story append.");
                }));
            return true;
        }
        catch (Exception failure)
        {
            operationFailure = failure;
            throw;
        }
        finally
        {
            if (root != null)
            {
                try { new TrustedLocalFileScope([root]).DeleteOwnedTree(root); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    // Once the journal is published it owns both images. An
                    // orphaned preparation file does not change its decision.
                    try { _logger.LogWarning(cleanup, "Story append staging cleanup requires follow-up. Previous failure: {Failure}", operationFailure?.GetType().Name); }
                    catch { /* Preserve the established result even if logging fails. */ }
                }
            }
        }
    }
}
