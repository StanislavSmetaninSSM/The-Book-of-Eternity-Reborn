using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.Services.GmWorkers;

namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    // Lease-local identities only. Fresh permission remains MainAdmission.Validate;
    // neither a retired registration nor a past successful observation grants it.
    internal sealed class RetiredWorkerRemoteAdmission
    {
        private readonly CanonicalWriteLease _lease;
        private readonly GmWorkerRootContext _registration;
        private readonly MainAdmission _main;
        private readonly object _access;
        private readonly GmMainOperationClient _remote;
        private readonly string _generation;
        internal RetiredWorkerRemoteAdmission(CanonicalWriteLease lease, GmWorkerRootContext registration,
            MainAdmission main, object access, GmMainOperationClient remote)
        {
            _lease = lease; _registration = registration; _main = main;
            _access = access; _remote = remote; _generation = remote.Identity.GenerationId;
        }
        internal void RequireLocalPair(FileSystemManager files, CanonicalWriteLease lease)
        {
            if (!ReferenceEquals(lease, _lease) || !ReferenceEquals(files, lease.Owner) || !lease.IsActive ||
                !ReferenceEquals(lease.MainAdmission, _main))
                throw GmSessionRunPersistence.Invalid();
            _registration.RequireRetiredRemoteCandidate(files);
            _main.RequireRetiredRemoteAccess(lease, _access, _remote, _generation);
        }
    }

    // A one-original close wait captures DATA about its already admitted
    // retired registration and shared remote access. It does not grant
    // worker, generation, or Main authority. The physical lease must still
    // bind that exact registration and run the ordinary fresh validation.
    internal sealed class RetiredWorkerFinalizationWait
    {
        private readonly GmWorkerRootContext _registration;
        private readonly MainAdmission _closing;
        private readonly MainAdmission _owner;
        private readonly Action _requireOriginal;
        internal RetiredWorkerFinalizationWait(GmWorkerRootContext registration, MainAdmission closing,
            MainAdmission owner, Action requireOriginal)
        {
            _registration = registration; _closing = closing; _owner = owner; _requireOriginal = requireOriginal;
        }
        internal void RequireOriginal() => _requireOriginal();
        internal void RequirePhysicalFrame(MainAdmission? physical)
        {
            RequireOriginal();
            if (physical is not { PhysicalScope: true, Acquired: true, Closed: false, BoundClosing: true } ||
                !physical.SharesAccess(_closing) || !physical.SharesAccess(_owner))
                throw GmSessionRunPersistence.Invalid();
        }
        internal void Bind(CanonicalWriteLease lease)
        {
            var physical = lease.MainAdmission;
            RequirePhysicalFrame(physical);
            if (lease.Purpose != CanonicalWritePurpose.SessionFinalization ||
                !physical!.TryBindRetiredWorker(lease, _registration))
                throw GmSessionRunPersistence.Invalid();
        }
    }

    internal sealed partial class MainAdmission
    {
        internal RetiredWorkerFinalizationWait CaptureRetiredWorkerFinalizationWait(
            GmWorkerRootContext registration, MainAdmission owner, string expectedGeneration)
        {
            var access = _access ?? throw GmSessionRunPersistence.Invalid();
            var remote = access.Remote ?? throw GmSessionRunPersistence.Invalid();
            void RequireOriginal()
            {
                registration.RequireRetiredRemoteCandidate(_files);
                if (_closed || !Acquired || !BoundClosing || !Closing || PhysicalScope || MetadataOnly ||
                    !WasRemote || _workerPurpose != null || !access.WorkerObservationRequired ||
                    !ReferenceEquals(_access, access) || !ReferenceEquals(_access?.Remote, remote) ||
                    remote.Identity.GenerationId != expectedGeneration || ActiveGeneration != expectedGeneration ||
                    owner.Closed || !owner.Acquired || !owner.OwnsRemote ||
                    owner.RootIdentity != RootIdentity || !ReferenceEquals(owner._access, access) ||
                    owner.ActiveGeneration != expectedGeneration)
                    throw GmSessionRunPersistence.Invalid();
            }
            RequireOriginal();
            return new RetiredWorkerFinalizationWait(registration, this, owner, RequireOriginal);
        }

        internal bool TryBindRetiredWorker(CanonicalWriteLease lease, GmWorkerRootContext registration)
        {
            if (!registration.IsRetired) return false;
            registration.RequireRetiredRemoteCandidate(_files);
            var access = _access ?? throw GmSessionRunPersistence.Invalid();
            var remote = access.Remote ?? throw GmSessionRunPersistence.Invalid();
            RequireRetiredRemoteAccess(lease, access, remote, remote.Identity.GenerationId);
            var binding = new RetiredWorkerRemoteAdmission(lease, registration, this, access, remote);
            lease.RetiredWorkerAdmission = binding;
            // Identity registration is not a grant. The immediately following
            // ordinary recovery/finalization checkpoint performs the existing
            // fresh Validate, including both registration checks, before effects.
            return true;
        }
        internal void RequireRetiredRemoteAccess(CanonicalWriteLease lease, object access,
            GmMainOperationClient remote, string generation)
        {
            if (_closed || !ReferenceEquals(_access, access) || !ReferenceEquals(_access?.Remote, remote) ||
                _access?.WorkerObservationRequired != true || _workerPurpose != null || lease.WorkerPurpose != null ||
                !ReferenceEquals(lease.MainAdmission, this) || RootIdentity != lease.Owner.CanonicalRootAuthorityIdentity ||
                remote.Identity.GenerationId != generation)
                throw GmSessionRunPersistence.Invalid();
            if (lease.Purpose == CanonicalWritePurpose.SessionFinalization)
            {
                if (!BoundClosing || !Closing) throw GmSessionRunPersistence.Invalid();
            }
            else if (lease.Purpose is not (CanonicalWritePurpose.SessionMutation or CanonicalWritePurpose.PublicationReadQuiescence) ||
                     Closing || BoundClosing)
                throw GmSessionRunPersistence.Invalid();
        }
    }
}
