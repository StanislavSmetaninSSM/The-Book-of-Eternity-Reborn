using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services.GmRuntime;

internal static partial class GmMainParticipatingControl
{
    // One exchange on the existing connection. Only buffers survive between
    // frames; canonical leases never span caller parsing, dispatch or waits.
    private sealed class DaemonExchange : IDisposable
    {
        private const int ChunkBytes=32768;
        private readonly MemoryStream incoming=new();
        private string? transfer,expectedHash;
        private long length,offset;
        private bool receiving;
        private byte[]? outgoing;
        private sealed class Request
        {
            public string? Action {get;set;}
            public string[] Paths {get;set;}=[];
            public string[] DigestPaths {get;set;}=[];
            public string[] Trees {get;set;}=[];
            public Dictionary<string,string?> Expected {get;set;}=new();
            public string? Path {get;set;}
            public string? Bytes {get;set;}
            public string? Generation {get;set;}
            public TerminalWaitIdentity? TerminalWait {get;set;}
        }
        private sealed record TerminalWaitIdentity(string ActionId, string Generation);
        private sealed class WitnessChangedException : InvalidOperationException { }
        private sealed record FileObservation(string Path,string Kind,byte[]? Bytes,string? Hash,DateTime? LastWriteTimeUtc,
            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool DigestOnly = false);
        private sealed record TreeObservation(string Path,string[] Files);
        internal Func<Command,long,Task>? WriteDigestProgressAsync { get; init; }
        internal bool HasPending=>receiving||outgoing!=null;
        internal void Reset(){incoming.SetLength(0);outgoing=null;transfer=null;receiving=false;}
        public void Dispose()=>incoming.Dispose();

        internal async Task<Dictionary<string,object?>> HandleAsync(FileSystemManager files,Command command,CommandResult result,
            Func<Task>? onOriginalSharing,Action? validateOriginalWait)
        {
            try
            {
                switch(command.Action)
                {
                    case "daemon-request-begin":
                        if(receiving||outgoing!=null||!Guid.TryParseExact(command.Transfer,"N",out var id)||id.ToString("N")!=command.Transfer||
                            command.Length<0||command.Hash?.Length!=64||command.Hash.Any(c=>!char.IsAsciiHexDigit(c)))
                            throw new InvalidDataException("Invalid daemon exchange header.");
                        transfer=command.Transfer;length=command.Length;expectedHash=command.Hash;incoming.SetLength(0);receiving=true;
                        return new();
                    case "daemon-request-chunk":
                        if(!receiving||command.Transfer!=transfer||command.Offset!=incoming.Length)throw new InvalidDataException("Invalid daemon chunk.");
                        var chunk=Convert.FromBase64String(command.Bytes??throw new InvalidDataException());
                        if(chunk.Length is <1 or >ChunkBytes||checked(incoming.Length+chunk.Length)>length)throw new InvalidDataException("Invalid daemon chunk length.");
                        incoming.Write(chunk);return new();
                    case "daemon-request-end":
                        if(!receiving||command.Transfer!=transfer||incoming.Length!=length)throw new InvalidDataException("Incomplete daemon request.");
                        var bytes=incoming.ToArray();
                        if(GmHelperCanonicalScope.Hash(bytes)!=expectedHash)throw new InvalidDataException("Daemon request hash mismatch.");
                        receiving=false;incoming.SetLength(0);
                        var request=JsonSerializer.Deserialize<Request>(bytes,MainOperationReader.Json)??throw new InvalidDataException();
                        if(command.DigestProgress && (request.Action!="snapshot" || request.DigestPaths.Length==0))
                            throw new InvalidDataException("Digest progress requires an explicit digest batch.");
                        object payload;
                        if(request.Action=="snapshot")
                        {
                            Func<long,Task>? report = command.DigestProgress && WriteDigestProgressAsync is { } write
                                ? count => write(command,count) : null;
                            try {payload=await SnapshotAsync(files,request,report,onOriginalSharing:onOriginalSharing,validateOriginalWait:validateOriginalWait);}
                            catch (Exception failure)
                            {
                                result.ReadRefused = true;
                                if (request.TerminalWait == null &&
                                    request.Paths is ["input/turn_request.json"] &&
                                    request.DigestPaths.Length == 0 && request.Trees.Length == 0 && request.Expected.Count == 0 &&
                                    files.ObservePreEffectBrowserPhaseRefusal(failure) is { } owner &&
                                    (request.Generation == null || request.Generation == owner.Generation))
                                    result.InitialOwnerContention = owner;
                                if (files.ObserveTerminalProcessingRefusal(failure) is { } handoff)
                                {
                                    if (request.TerminalWait is { } wait)
                                    {
                                        // Annotate an existing before-effect refusal only. This grants no
                                        // read lease, returns no DATA, and cannot satisfy a witness.
                                        if (request.Trees.Length == 0 &&
                                            (request.Paths.Length != 0 || request.DigestPaths.Length != 0) &&
                                            (request.Generation == null || request.Generation == wait.Generation) &&
                                            MatchesOriginalTerminalWait(files,wait,handoff))
                                            result.TerminalProcessingRefusal = (handoff.ActionId, handoff.Generation, null);
                                    }
                                    else if (request.Paths is [var memberPath] &&
                                        memberPath is ("input/turn_request.json" or "ready/turn_complete.json" or "ready/turn_error.json") &&
                                        request.DigestPaths.Length == 0 && request.Trees.Length == 0 && request.Expected.Count == 0)
                                        result.TerminalProcessingRefusal = (handoff.ActionId, handoff.Generation, memberPath);
                                }
                                throw;
                            }
                        }
                        else if (request.Action == "repair-marker")
                        {
                            try
                            {
                                using var doc = JsonDocument.Parse(bytes);
                                var fields = doc.RootElement.EnumerateObject();
                                if (!OperatingSystem.IsLinux() || !fields.MoveNext() ||
                                    !fields.Current.NameEquals("action") ||
                                    fields.Current.Value.GetString() != "repair-marker" || fields.MoveNext())
                                    throw new InvalidDataException("Repair marker observation accepts only its fixed Linux action.");
                                payload = await SnapshotAsync(files, new Request
                                {
                                    Paths = ["game_state/control/validation_repair_request.json"]
                                }, null, repairMarker: true);
                            }
                            catch { result.ReadRefused = true; throw; }
                        }
                        else if(request.Action=="terminal-progress")
                        {
                            try
                            {
                                ValidateTerminalProgressRequest(bytes,request.TerminalWait);
                                payload=await ObserveTerminalProgressAsync(files,onOriginalSharing,validateOriginalWait);
                            }
                            catch(Exception failure)
                            {
                                result.ReadRefused=true;
                                // Read-only metadata has no DATA/authority on a
                                // refusal. Only the already dispatched original's
                                // exact pre-effect terminalProcessing handoff can
                                // be reported, using the same cohort predicate.
                                if(request.TerminalWait is { } wait &&
                                    files.ObserveTerminalProcessingRefusal(failure) is { } handoff &&
                                    MatchesOriginalTerminalWait(files,wait,handoff))
                                    result.TerminalProcessingRefusal=(handoff.ActionId,handoff.Generation,null);
                                throw;
                            }
                        }
                        else if(request.Action is "write-if-current" or "delete-if-current")payload=await ConditionalAsync(files,request,result,onOriginalSharing,validateOriginalWait);
                        else throw new InvalidDataException("Unknown daemon request.");
                        outgoing=JsonSerializer.SerializeToUtf8Bytes(payload,MainOperationReader.Json);offset=0;
                        return new(){["transfer"]=transfer,["length"]=outgoing.LongLength,["hash"]=GmHelperCanonicalScope.Hash(outgoing)};
                    case "daemon-response-chunk":
                        if(outgoing==null||command.Transfer!=transfer||command.Offset!=offset)throw new InvalidDataException("Invalid daemon response offset.");
                        var count=(int)Math.Min(ChunkBytes,outgoing.LongLength-offset);
                        var encoded=Convert.ToBase64String(outgoing,checked((int)offset),count);offset=checked(offset+count);
                        var complete=offset==outgoing.LongLength;
                        var reply=new Dictionary<string,object?>{["transfer"]=transfer,["offset"]=command.Offset,["bytes"]=encoded,["complete"]=complete};
                        if(complete){outgoing=null;transfer=null;}return reply;
                    default:throw new InvalidDataException("Unknown daemon exchange command.");
                }
            }
            catch {Reset();throw;}
        }

        private static async Task<object> SnapshotAsync(FileSystemManager files,Request request,Func<long,Task>? writeProgress,
            bool repairMarker = false,Func<Task>? onOriginalSharing=null,Action? validateOriginalWait=null)
        {
            if(request.Generation!=null&&(!SessionOperationContext.TryGetExpectedGeneration(files.BasePath,out var bound)||bound!=request.Generation))return new {matches=false};
            await using var lease = repairMarker
                ? await files.TryAcquireDaemonObservationLeaseAsync()
                : await files.AcquireCanonicalWriteLeaseAsync(CanonicalWritePurpose.PublicationReadQuiescence,
                    onOriginalCommandSharing:onOriginalSharing,validateOriginalCommandWait:validateOriginalWait);
            if (lease == null)
                return new { matches = false, deferred = true };
            var scope=new GmHelperCanonicalScope(files,lease,false);
            if(request.Generation!=null&&files.ReadLocalGenerationSnapshot(lease).Binding.Id!=request.Generation)return new {matches=false};
            if(!await MatchesAsync(files,lease,scope,request.Expected))return new {matches=false};
            var comparer=OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal;
            var fullPaths=new HashSet<string>(request.Paths.Select(scope.Normalize),comparer);
            var digestPaths=new HashSet<string>(comparer);
            if (request.DigestPaths.Length != 0)
            {
                // Projection is restricted to a finite, witnessed batch on this
                // generation. It cannot change namespace or mutation admission.
                if (request.Generation == null || request.Expected.Count == 0 || request.Trees.Length != 0 ||
                    request.Expected.Keys.Any(path => !fullPaths.Contains(scope.Normalize(path))))
                    throw new InvalidDataException("Digest snapshot requires full witnesses and no tree expansion.");
                foreach (var entry in request.DigestPaths)
                {
                    var path=scope.Normalize(entry);
                    if (fullPaths.Contains(path) || !digestPaths.Add(path))
                        throw new InvalidDataException("Conflicting daemon snapshot representations.");
                }
            }
            var trees=new List<TreeObservation>();
            foreach(var tree in request.Trees)
            {
                var path=scope.Normalize(tree);var members=scope.List(path);
                trees.Add(new(path,members));foreach(var member in members)fullPaths.Add(member);
            }
            var observations=new List<FileObservation>();
            var totalDigestBytes = 0L;
            var lastReport = Stopwatch.GetTimestamp();
            Task ObserveDigestBytesAsync(int count)
            {
                totalDigestBytes = checked(totalDigestBytes + count);
                var now = Stopwatch.GetTimestamp();
                // Announce the first consumed chunk, then coalesce actual work.
                // Neither a stalled read nor an elapsed timer emits a frame.
                if (totalDigestBytes != count && Stopwatch.GetElapsedTime(lastReport,now) < TimeSpan.FromSeconds(1))
                    return Task.CompletedTask;
                lastReport = now;
                return writeProgress!(totalDigestBytes);
            }
            Func<int,Task>? digestProgress = writeProgress == null ? null : ObserveDigestBytesAsync;
            foreach(var path in fullPaths.Concat(digestPaths).OrderBy(p=>p,comparer))
            {
                var kind=scope.Kind(path);
                if (digestPaths.Contains(path))
                {
                    var hash=kind==TrustedLocalNamespaceKind.File
                        ? await files.ReadExactOrdinarySha256Async(lease,path,digestProgress)
                        : null;
                    if (kind==TrustedLocalNamespaceKind.File && hash==null)
                        throw new IOException("Daemon digest input disappeared during the observation.");
                    observations.Add(new(path,kind.ToString(),null,hash?.ToLowerInvariant(),null,DigestOnly:true));
                    continue;
                }
                var snapshot=kind==TrustedLocalNamespaceKind.File?await files.ReadFileSnapshotAsync(lease,path):null;
                observations.Add(new(path,kind.ToString(),snapshot?.Content,GmHelperCanonicalScope.Hash(snapshot?.Content),snapshot?.LastWriteTimeUtc));
            }
            // The dynamic manifest/request witnesses stay exact through the whole
            // batch, including admitted read hooks. No JSON grants authority.
            if(!await MatchesAsync(files,lease,scope,request.Expected))return new {matches=false};
            files.VerifyCurrentSessionOperation(lease);
            return new {matches=true,generation=files.ReadLocalGenerationSnapshot(lease).Binding.Id,files=observations,trees};
        }

        private static bool MatchesOriginalTerminalWait(FileSystemManager files,TerminalWaitIdentity wait,
            (string ActionId,string Generation) handoff) =>
            wait.ActionId==handoff.ActionId && wait.Generation==handoff.Generation &&
            SessionOperationContext.TryGetExpectedGeneration(files.BasePath,out var bound) && bound==wait.Generation;

        private static void ValidateTerminalProgressRequest(byte[] bytes,TerminalWaitIdentity? wait)
        {
            using var doc=JsonDocument.Parse(bytes);
            var fields=doc.RootElement.EnumerateObject().ToArray();
            if(fields.Length is <1 or >2 || fields.Count(f=>f.NameEquals("action"))!=1 ||
                fields.Any(f=>!f.NameEquals("action")&&!f.NameEquals("terminalWait")) ||
                fields.Single(f=>f.NameEquals("action")).Value.GetString()!="terminal-progress")
                throw new InvalidDataException("Terminal progress accepts only its fixed action and optional original wait.");
            if(fields.Length==1)
            {
                if(wait!=null)throw new InvalidDataException("Unexpected terminal progress wait.");
                return;
            }
            var identity=fields.Single(f=>f.NameEquals("terminalWait")).Value;
            if(wait==null || identity.ValueKind!=JsonValueKind.Object)
                throw new InvalidDataException("Invalid original terminal progress wait.");
            var members=identity.EnumerateObject().ToArray();
            if(members.Length!=2 || members.Count(f=>f.NameEquals("actionId"))!=1 ||
                members.Count(f=>f.NameEquals("generation"))!=1 ||
                !Guid.TryParseExact(wait.ActionId,"N",out var action) || action.ToString("N")!=wait.ActionId ||
                !Guid.TryParseExact(wait.Generation,"N",out var generation) || generation.ToString("N")!=wait.Generation)
                throw new InvalidDataException("Invalid exact original terminal progress wait.");
        }

        private sealed record TerminalProgressFile(string Path,long Length,long LastWriteUtcTicks);

        private static async Task<object> ObserveTerminalProgressAsync(FileSystemManager files,Func<Task>? onOriginalSharing,Action? validateOriginalWait)
        {
            await using var lease=await files.AcquireCanonicalWriteLeaseAsync(CanonicalWritePurpose.PublicationReadQuiescence,
                    onOriginalCommandSharing:onOriginalSharing,validateOriginalCommandWait:validateOriginalWait);
            var scope=new GmHelperCanonicalScope(files,lease,false);
            var observations=new List<TerminalProgressFile>();
            foreach(var root in new[]{"output","game_state","lore"})
            foreach(var path in scope.List(root))
            {
                // Same leaf policy as the watcher, before opening any payload.
                if(path.EndsWith(".tmp",StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith("game_state/control/",StringComparison.OrdinalIgnoreCase))continue;
                var opened=await files.OpenReadOnlyOrdinaryFileAsync(lease,path);
                if(opened==null)continue; // A disappeared observation was not a file row in the old watcher.
                await using(opened)
                {
                    try
                    {
                        var ticks=File.GetLastWriteTimeUtc(opened.Stream.SafeFileHandle).Ticks;
                        opened.Complete();
                        observations.Add(new(path,opened.Length,ticks));
                    }
                    catch {opened.Abandon();throw;}
                }
            }
            files.VerifyCurrentSessionOperation(lease);
            return new {matches=true,generation=files.ReadLocalGenerationSnapshot(lease).Binding.Id,files=observations};
        }

        private static async Task<bool> MatchesAsync(FileSystemManager files,FileSystemManager.CanonicalWriteLease lease,
            GmHelperCanonicalScope scope,IReadOnlyDictionary<string,string?> expected)
        {
            files.VerifyCurrentSessionOperation(lease);
            foreach(var entry in expected)
                if(GmHelperCanonicalScope.Hash(await files.ReadFileBytesAsync(lease,scope.Normalize(entry.Key)))!=entry.Value)return false;
            files.VerifyCurrentSessionOperation(lease);return true;
        }

        private static async Task<object> ConditionalAsync(FileSystemManager files,Request request,CommandResult result,Func<Task>? onOriginalSharing,Action? validateOriginalWait)
        {
            // Existing mutation role is unchanged; broader reads cannot create a
            // broader writer. The target itself must have an explicit witness.
            var path=NormalizeControlPath(request.Path);
            if(request.Generation==null||!SessionOperationContext.TryGetExpectedGeneration(files.BasePath,out var bound)||bound!=request.Generation)return new {matches=false};
            await using var lease=await files.AcquireCanonicalWriteLeaseAsync(onOriginalCommandSharing:onOriginalSharing,validateOriginalCommandWait:validateOriginalWait);
            files.EnsureWorkerGeneralMutationAllowed(lease);
            var scope=new GmHelperCanonicalScope(files,lease,false);
            var comparer=OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal;
            var expected=new Dictionary<string,string?>(comparer);
            foreach(var entry in request.Expected)
                if(!expected.TryAdd(scope.Normalize(entry.Key),entry.Value))throw new InvalidDataException("Duplicate daemon witness.");
            if(!expected.ContainsKey(path))throw new InvalidDataException("Missing daemon target witness.");
            async Task ValidateAsync(){if(request.Generation==null||files.ReadLocalGenerationSnapshot(lease).Binding.Id!=request.Generation||!await MatchesAsync(files,lease,scope,expected))throw new WitnessChangedException();}
            try
            {
                await ValidateAsync();
                var before=await files.ReadFileBytesAsync(lease,path);
                var after=request.Action=="delete-if-current"?null:Convert.FromBase64String(request.Bytes??throw new InvalidDataException());
                result.Publication=await files.PublishLocalFilesAsync(lease,[new(path,before,after)],validatePreparedNamespace:ValidateAsync);
                files.RequireCommittedLocalPublication(result.Publication);
                return new {matches=true};
            }
            catch(WitnessChangedException){return new {matches=false};}
        }
    }
}
