namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    // Persistent empty runtime lock name; the physical handle, never the name
    // or file contents, owns opening order. It conveys no canonical authority.
    internal string CanonicalOpeningLockPath =>
        Path.Combine(RuntimeRootPath, "locks", "canonical-opening.lock");

    private sealed class CanonicalOpeningGate(FileSystemManager files, string path,
        FileStream stream, PhysicalFileAuthority.StableDirectory parent) : IDisposable
    {
        private bool _closed;

        internal void RequireCurrent()
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            files.EnsureRuntimePathIsSafe(path);
            PhysicalFileAuthority.EnsureHandleMatchesExpectedPath(stream.SafeFileHandle,
                path, "Canonical opening lock");
        }

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            try { stream.Dispose(); }
            finally { parent.Dispose(); }
        }
    }

    /// <summary>
    /// Serializes only the open of the original canonical lease. The first
    /// opened turnstile owner keeps it through physical constructor contention;
    /// later contenders cannot win the canonical free interval before it.
    /// </summary>
    private async Task<CanonicalOpeningGate> AcquireCanonicalOpeningGateAsync(
        string lockParentPath, object occurrence, bool tryOnce, bool independentWait,
        Func<Task>? onOriginalWait, Func<Task>? keepAlive, CancellationToken token)
    {
        var path = CanonicalOpeningLockPath;
        var contention = new OrdinaryContentionWait();
        for (var attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            EnsureRuntimePathIsSafe(path);
            var parent = EnsureStableRuntimeDirectory(lockParentPath);
            FileStream stream;
            try
            {
                stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                    FileShare.None, bufferSize: 1, FileOptions.Asynchronous);
            }
            catch (IOException failure) when (IsSupportedConstructorSharingFailure(failure))
            {
                parent.Dispose();
                if (tryOnce || onOriginalWait == null && !independentWait && attempt >= CanonicalWriteLockRetryCount - 1)
                    throw new CanonicalLockContention(this, occurrence, failure);
                if (onOriginalWait != null)
                {
                    await onOriginalWait();
                    await contention.WaitAsync(token, keepAlive);
                }
                else if (independentWait)
                    await contention.WaitAsync(token, keepAlive);
                else
                    await Task.Delay(TransientFileAccessRetryDelay, token);
                continue;
            }
            catch
            {
                parent.Dispose();
                throw;
            }

            var gate = new CanonicalOpeningGate(this, path, stream, parent);
            try
            {
                gate.RequireCurrent();
                return gate;
            }
            catch
            {
                gate.Dispose();
                throw;
            }
        }
    }
}
